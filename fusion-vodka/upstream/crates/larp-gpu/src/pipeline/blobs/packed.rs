//! BigGoose PSO packs live *inside* the existing adapter/driver/PIX scope.
//! One process owns the append handles. Others use a read-only snapshot and
//! keep the existing atomic loose writer for misses. No interprocess waits.
//!
//! A fixed-size index row commits a payload already appended to the data file.
//! A torn last row is ignored (and repaired only by the next exclusive writer).
//! A bad row cannot redirect a key or shift following rows. Verify the driver's
//! bytes at use, including after an OS crash which may reorder the two writes.
//! No payload is edited or reclaimed in place while another process can read.

use std::collections::HashMap;
use std::fs::{File, OpenOptions};
use std::io::{self, BufReader, Read, Seek, SeekFrom, Write};
use std::os::windows::fs::{FileExt, OpenOptionsExt};
use std::path::Path;
use std::sync::{Arc, Mutex, RwLock};

pub(super) const DATA: &str = "biggoose-psos-v1.data";
pub(super) const INDEX: &str = "biggoose-psos-v1.index";
pub(super) const ROW: usize = 64;
const MAX_BLOB: u64 = 64 << 20;
const MAX_ROWS: u64 = 1 << 20;
type Key = [u8; 16];

#[derive(Clone, Copy)]
struct Span {
    offset: u64,
    len: u64,
    digest: [u8; 16],
}

impl Span {
    fn encode(self, key: Key) -> [u8; ROW] {
        let mut row = [0; ROW];
        row[..16].copy_from_slice(&key);
        row[16..24].copy_from_slice(&self.offset.to_le_bytes());
        row[24..32].copy_from_slice(&self.len.to_le_bytes());
        row[32..48].copy_from_slice(&self.digest);
        let sum = blake3::hash(&row[..48]);
        row[48..].copy_from_slice(&sum.as_bytes()[..16]);
        row
    }

    fn decode(row: &[u8; ROW], end: u64) -> Option<(Key, Self)> {
        if row[48..] != blake3::hash(&row[..48]).as_bytes()[..16] {
            return None;
        }
        let offset = u64::from_le_bytes(row[16..24].try_into().ok()?);
        let len = u64::from_le_bytes(row[24..32].try_into().ok()?);
        if !(1..=MAX_BLOB).contains(&len) || offset.checked_add(len)? > end {
            return None;
        }
        Some((row[..16].try_into().ok()?, Self { offset, len, digest: row[32..48].try_into().ok()? }))
    }
}

struct Writer {
    index: File,
    data: File,
    rows: u64,
    offset: u64,
}

impl Writer {
    fn open(dir: &Path) -> io::Result<Self> {
        // FILE_SHARE_READ only: opening either file for write or delete now
        // fails with a sharing violation until this process closes both.
        let mut options = OpenOptions::new();
        options.read(true).write(true).create(true).truncate(false).share_mode(1);
        let mut index = options.open(dir.join(INDEX))?;
        let mut data = options.open(dir.join(DATA))?;
        let bytes = index.metadata()?.len();
        let rows = bytes / ROW as u64;
        let valid = rows * ROW as u64;
        if bytes != valid {
            index.set_len(valid)?;
        }
        index.seek(SeekFrom::Start(valid))?;
        let offset = data.seek(SeekFrom::End(0))?;
        Ok(Self { index, data, rows, offset })
    }

    fn append(&mut self, key: Key, bytes: &[u8], digest: [u8; 16]) -> io::Result<Span> {
        let span = Span { offset: self.offset, len: bytes.len() as u64, digest };
        self.data.write_all(bytes)?;
        self.index.write_all(&span.encode(key))?;
        self.rows += 1;
        self.offset += span.len;
        Ok(span)
    }
}

pub(super) struct Pack {
    entries: RwLock<HashMap<Key, Span>>,
    reader: RwLock<Option<File>>,
    writer: Mutex<Option<Writer>>,
}

impl Pack {
    pub(super) fn open(dir: &Path) -> io::Result<Self> {
        // Read-only media and another instance are both supported.
        let writer = std::fs::create_dir_all(dir).and_then(|_| Writer::open(dir)).ok();
        let file = File::open(dir.join(INDEX))?;
        let rows = file.metadata()?.len() / ROW as u64;
        if rows > MAX_ROWS {
            return Err(io::Error::new(io::ErrorKind::InvalidData, "oversized PSO index"));
        }
        let reader = File::open(dir.join(DATA))?;
        let end = reader.metadata()?.len();
        let mut index = BufReader::with_capacity(128 << 10, file);
        let mut entries = HashMap::with_capacity((rows as usize).min(128 << 10));
        let mut invalid = 0u64;
        let mut row = [0; ROW];
        for _ in 0..rows {
            index.read_exact(&mut row)?;
            if let Some((key, span)) = Span::decode(&row, end) {
                entries.insert(key, span);
            } else {
                invalid += 1;
            }
        }
        super::COUNTS.packed_failures.fetch_add(invalid, std::sync::atomic::Ordering::Relaxed);
        tracing::info!(entries = entries.len(), rows, invalid, writable = writer.is_some(), "pipeline blobs: opened PSO pack");
        Ok(Self { entries: RwLock::new(entries), reader: RwLock::new(Some(reader)), writer: Mutex::new(writer) })
    }

    pub(super) fn has(&self, key: &Key) -> bool {
        self.entries.read().unwrap_or_else(|e| e.into_inner()).contains_key(key)
    }

    pub(super) fn invalidate(&self, key: &Key) {
        self.entries.write().unwrap_or_else(|e| e.into_inner()).remove(key);
    }

    pub(super) fn read(&self, key: &Key) -> io::Result<Option<Arc<[u8]>>> {
        let span = self.entries.read().unwrap_or_else(|e| e.into_inner()).get(key).copied();
        let Some(span) = span else { return Ok(None) };
        let held = self.reader.read().unwrap_or_else(|e| e.into_inner());
        let reader = held.as_ref().ok_or(io::ErrorKind::NotFound)?;
        let mut bytes = vec![0; span.len as usize];
        let mut n = 0;
        while n < bytes.len() {
            let count = reader.seek_read(&mut bytes[n..], span.offset + n as u64)?;
            if count == 0 {
                return Err(io::ErrorKind::UnexpectedEof.into());
            }
            n += count;
        }
        if blake3::hash(&bytes).as_bytes()[..16] != span.digest {
            return Err(io::Error::new(io::ErrorKind::InvalidData, "damaged PSO payload"));
        }
        Ok(Some(bytes.into()))
    }

    /// A false result means the caller must use the normal loose writer.
    /// This runs on the existing bounded blob workers, never a draw thread.
    pub(super) fn put(&self, key: Key, bytes: &[u8]) -> bool {
        if !(1..=MAX_BLOB).contains(&(bytes.len() as u64)) {
            return false;
        }
        // Let the existing worker shards hash large entries in parallel.
        let mut digest = [0; 16];
        digest.copy_from_slice(&blake3::hash(bytes).as_bytes()[..16]);
        let mut slot = self.writer.lock().unwrap_or_else(|e| e.into_inner());
        let Some(writer) = slot.as_mut() else { return false };
        if writer.rows >= MAX_ROWS {
            return false;
        }
        match writer.append(key, bytes, digest) {
            Ok(span) => {
                self.entries.write().unwrap_or_else(|e| e.into_inner()).insert(key, span);
                true
            }
            Err(error) => {
                // Never append after a partial row. A later open repairs the
                // tail under the exclusive handle before accepting more work.
                *slot = None;
                super::COUNTS.packed_failures.fetch_add(1, std::sync::atomic::Ordering::Relaxed);
                tracing::warn!(%error, "pipeline blobs: pack unavailable, using individual files");
                false
            }
        }
    }

    #[cfg(test)]
    pub(super) fn close_writer(&self) {
        *self.writer.lock().unwrap_or_else(|e| e.into_inner()) = None;
    }

    #[cfg(test)]
    pub(super) fn close_reader(&self) {
        *self.reader.write().unwrap_or_else(|e| e.into_inner()) = None;
    }
}
