//! Byte-oriented translation storage. Use the entire conversion key in the
//! directory index. Sharding only chooses the lock and the two files to open.
//! The serialized shader already authenticates its key and body; keep that
//! validation on both storage paths, outside the shard lock.
use std::collections::HashMap;
use std::fs::{File, OpenOptions};
use std::io::{self, BufReader, Read, Seek, SeekFrom, Write};
use std::path::Path;
use std::sync::Mutex;

use super::CacheKey;

const DIRECTORY: &str = "biggoose-translations-v1";
const SHARDS: usize = 32;
const ROW: usize = 64;
// Bound cold index scans to 1 MiB per shard. Very large records, exhausted
// shards and secondary writers retain the original atomic loose-file path.
const MAX_ROWS: u64 = 16_384;
const MAX_BYTES: u64 = 16 * 1024 * 1024;

#[derive(Debug, Default)]
pub(super) struct Translations {
    slots: [Mutex<Option<Shard>>; SHARDS],
}

fn shard_id(key: &CacheKey) -> usize {
    usize::from(key.as_bytes()[0]) % SHARDS
}

impl Translations {
    // Probes never create a directory, claim a writer, or repair disk contents.
    // A passive reader can follow new rows on a miss without rescanning old ones.
    pub(super) fn read(&self, root: &Path, key: &CacheKey) -> Option<Vec<u8>> {
        let id = shard_id(key);
        let mut slot = self.slots[id].lock().ok()?;
        if slot.is_none() {
            *slot = Some(Shard::open(root, id, false).ok()?);
        }
        let shard = slot.as_mut()?;
        if !shard.writable && !shard.entries.contains_key(key) {
            shard.refresh().ok()?;
        }
        shard.read(key).ok()
    }

    pub(super) fn store(&self, root: &Path, key: &CacheKey, bytes: &[u8]) -> bool {
        if bytes.len() as u64 > MAX_BYTES {
            return false;
        }
        let id = shard_id(key);
        let Ok(mut slot) = self.slots[id].lock() else {
            return false;
        };
        if slot.as_ref().is_none_or(|s| !s.writable) {
            // Only the writer can fix a torn row. Reopen after acquiring the
            // writer lease so writes by a previous process cannot be lost.
            let Ok(writer) = Shard::open(root, id, true) else {
                return false;
            };
            *slot = Some(writer);
        }
        let shard = slot.as_mut().expect("opened above");
        if shard.rows >= MAX_ROWS {
            return false;
        }
        if shard.append(key, bytes).is_err() {
            // Reopen on a later attempt. Either file may now have a partial tail.
            *slot = None;
            return false;
        }
        true
    }
}

#[derive(Clone, Copy, Debug)]
struct Range {
    start: u64,
    size: u64,
}

impl Range {
    fn row(self, key: &CacheKey) -> [u8; ROW] {
        let mut row = [0; ROW];
        row[..32].copy_from_slice(key.as_bytes());
        row[32..40].copy_from_slice(&self.start.to_le_bytes());
        row[40..48].copy_from_slice(&self.size.to_le_bytes());
        let digest = blake3::hash(&row[..48]);
        row[48..].copy_from_slice(&digest.as_bytes()[..16]);
        row
    }

    fn parse(row: &[u8; ROW], data_len: u64, id: usize) -> Option<(CacheKey, Self)> {
        if blake3::hash(&row[..48]).as_bytes()[..16] != row[48..] {
            return None;
        }
        let key = CacheKey(blake3::Hash::from_bytes(row[..32].try_into().ok()?));
        let start = u64::from_le_bytes(row[32..40].try_into().ok()?);
        let size = u64::from_le_bytes(row[40..48].try_into().ok()?);
        if shard_id(&key) != id || size > MAX_BYTES || start.checked_add(size)? > data_len {
            return None;
        }
        Some((key, Self { start, size }))
    }
}

// Windows denies other write handles while our index is open. On other
// platforms an interrupted process can leave a lease behind, in which case
// new writes safely fall back to the loose cache rather than stealing it.
#[cfg(not(windows))]
#[derive(Debug)]
struct Lease(std::path::PathBuf);
#[cfg(not(windows))]
impl Drop for Lease {
    fn drop(&mut self) {
        let _ = std::fs::remove_file(&self.0);
    }
}

#[derive(Debug)]
struct Shard {
    id: usize,
    entries: HashMap<CacheKey, Range>,
    data: File,
    index: File,
    rows: u64,
    writable: bool,
    #[cfg(not(windows))]
    _lease: Option<Lease>,
}

impl Shard {
    fn open(root: &Path, id: usize, writable: bool) -> io::Result<Self> {
        let directory = root.join(DIRECTORY);
        if writable {
            std::fs::create_dir_all(&directory)?;
        }
        let base = directory.join(format!("{id:02x}"));
        let mut options = OpenOptions::new();
        options
            .read(true)
            .write(writable)
            .create(writable)
            .truncate(false);
        #[cfg(windows)]
        if writable {
            use std::os::windows::fs::OpenOptionsExt;
            options.share_mode(1); // FILE_SHARE_READ
        }
        #[cfg(not(windows))]
        let lease = if writable {
            let path = base.with_extension("lock");
            File::create_new(&path)?;
            Some(Lease(path))
        } else {
            None
        };
        let index = options.open(base.with_extension("index"))?;
        let data = options.open(base.with_extension("data"))?;
        let mut shard = Self {
            id,
            entries: HashMap::new(),
            data,
            index,
            rows: 0,
            writable,
            #[cfg(not(windows))]
            _lease: lease,
        };
        shard.refresh()?;
        Ok(shard)
    }

    fn refresh(&mut self) -> io::Result<()> {
        let available = (self.index.metadata()?.len() / ROW as u64).min(MAX_ROWS);
        if available <= self.rows {
            return Ok(());
        }
        let end = self.data.metadata()?.len();
        self.index.seek(SeekFrom::Start(self.rows * ROW as u64))?;
        let mut reader = BufReader::new(&self.index);
        let mut row = [0; ROW];
        while self.rows < available {
            reader.read_exact(&mut row)?;
            if let Some((key, range)) = Range::parse(&row, end, self.id) {
                self.entries.insert(key, range);
            }
            self.rows += 1;
        }
        Ok(())
    }

    fn read(&mut self, key: &CacheKey) -> io::Result<Vec<u8>> {
        let range = self.entries.get(key).ok_or(io::ErrorKind::NotFound)?;
        self.data.seek(SeekFrom::Start(range.start))?;
        let mut bytes = vec![0; range.size as usize];
        self.data.read_exact(&mut bytes)?;
        Ok(bytes)
    }

    fn append(&mut self, key: &CacheKey, bytes: &[u8]) -> io::Result<()> {
        // Concurrent misses can race to publish the same deterministic result.
        // Compare on a duplicate only, so a damaged copy remains repairable.
        if self.entries.contains_key(key) && self.read(key).is_ok_and(|old| old == bytes) {
            return Ok(());
        }
        let start = self.data.seek(SeekFrom::End(0))?;
        self.data.write_all(bytes)?;
        let range = Range {
            start,
            size: bytes.len() as u64,
        };
        // This overwrites at most an incomplete index tail, never a committed
        // row. A crash before the row leaves unreferenced data, safe to ignore.
        self.index.seek(SeekFrom::Start(self.rows * ROW as u64))?;
        self.index.write_all(&range.row(key))?;
        self.rows += 1;
        self.entries.insert(*key, range);
        Ok(())
    }
}

#[cfg(test)]
#[path = "translations/tests.rs"]
mod tests;
