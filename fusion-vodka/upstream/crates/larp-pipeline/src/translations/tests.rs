use std::fs;
use std::path::PathBuf;

use super::*;
use crate::cache::{Cache, tests::Scratch};

// Many keys with the same shard and hash prefix exercise the full 256-bit lookup key.
fn key(n: u8) -> CacheKey {
    let mut bytes = [0; 32];
    bytes[31] = n;
    CacheKey(blake3::Hash::from_bytes(bytes))
}

fn ready(name: &str) -> (Scratch, Cache, PathBuf) {
    let scratch = Scratch::new(name);
    let cache = Cache::open(&scratch.0).unwrap();
    let base = scratch.0.join(DIRECTORY).join("00");
    (scratch, cache, base)
}

fn read(cache: &Cache, n: u8) -> Option<Vec<u8>> {
    cache.read_translation(&key(n), |bytes| Some(bytes.to_vec()))
}

// Only synthetic bytes. Exercise open/index cost on the first lookup after
// reopening and random-ish permutation reads with no OS cache eviction.
#[test]
#[ignore = "local filesystem benchmark"]
fn biggoose_cache_io_ab() {
    use std::time::Instant;
    const COUNT: usize = 4096;
    let keys: Vec<_> = (0..COUNT).map(|n| CacheKey::for_version("bg-io", 1, &n.to_le_bytes())).collect();
    let data: Vec<Vec<u8>> = (0..COUNT).map(|n| {
        let mut bytes = vec![0; 16*1024];
        blake3::Hasher::new().update(keys[n].as_bytes()).finalize_xof().fill(&mut bytes);
        bytes
    }).collect();
    for turn in 0..6 {
        let packed = matches!(turn, 0 | 3 | 4);
        let root = Scratch::new(if packed { "packed-ab" } else { "loose-ab" });
        let start = Instant::now();
        let cache = Cache::open(&root.0).unwrap();
        for (key, payload) in keys.iter().zip(&data) {
            if packed { cache.store_translation(key, payload).unwrap(); }
            else { cache.store(key, payload).unwrap(); }
        }
        drop(cache);
        let write = start.elapsed().as_micros();
        let mut reads = [0; 2];
        let start = Instant::now();
        let cache = Cache::open(&root.0).unwrap();
        for (pass, duration) in reads.iter_mut().enumerate() {
            let start = if pass == 0 { start } else { Instant::now() };
            for i in 0..COUNT {
                let n = i * 7919 % COUNT;
                let key = &keys[n];
                if packed {
                    assert_eq!(cache.read_translation(key, |b| (b == data[n]).then_some(())), Some(()));
                } else {
                    assert_eq!(fs::read(cache.path_for(key)).unwrap(), data[n]);
                }
            }
            *duration = start.elapsed().as_micros();
        }
        let files: usize = fs::read_dir(&root.0).unwrap().map(|e| fs::read_dir(e.unwrap().path()).unwrap().count()).sum();
        eprintln!("CACHE_AB packed={packed} files={files} write_us={write} reopen_us={} repeat_us={}",reads[0],reads[1]);
    }
}

#[test]
fn probing_does_not_create_or_promote_legacy_entries() {
    let (scratch, cache, _) = ready("legacy-probe");
    assert!(read(&cache, 1).is_none());
    assert_eq!(fs::read_dir(&scratch.0).unwrap().count(), 0);
    cache.store(&key(1), b"old").unwrap();
    assert_eq!(read(&cache, 1).unwrap(), b"old");
    assert!(!scratch.0.join(DIRECTORY).exists());
    fs::write(scratch.0.join(DIRECTORY), b"blocked").unwrap();
    cache.store_translation(&key(2), b"fallback").unwrap();
    assert_eq!(fs::read(cache.path_for(&key(2))).unwrap(), b"fallback");
    assert_eq!(read(&cache, 2).unwrap(), b"fallback");
}

#[test]
fn cloned_writers_share_an_index_and_deduplicate_racing_conversions() {
    let (scratch, cache, base) = ready("packed-races");
    let start = std::sync::Barrier::new(8);
    std::thread::scope(|scope| {
        let barrier = &start;
        // Each worker writes all keys in a different order.
        for worker in 0..8 {
            let copy = cache.clone();
            scope.spawn(move || {
                barrier.wait();
                for i in 0..32 {
                    let n = (i + worker) % 32;
                    copy.store_translation(&key(n), &[n; 2048]).unwrap();
                    assert_eq!(read(&copy, n).unwrap(), [n; 2048]);
                }
            });
        }
    });
    assert_eq!(
        fs::metadata(base.with_extension("index")).unwrap().len(),
        32 * ROW as u64
    );
    assert_eq!(
        fs::metadata(base.with_extension("data")).unwrap().len(),
        32 * 2048
    );
    drop(cache);
    let reopened = Cache::open(&scratch.0).unwrap();
    for i in 0..32 {
        assert!(!reopened.path_for(&key(i)).exists());
        assert_eq!(read(&reopened, i).unwrap(), [i; 2048]);
    }
}

#[test]
fn another_writer_can_read_and_fall_back_without_blocking_or_losing_appends() {
    let (scratch, first, _) = ready("busy-shard");
    first.store_translation(&key(1), b"a").unwrap();
    let other = Cache::open(&scratch.0).unwrap();
    assert_eq!(read(&other, 1).unwrap(), b"a");
    other.store_translation(&key(2), b"b").unwrap();
    assert_eq!(fs::read(other.path_for(&key(2))).unwrap(), b"b");
    first.store_translation(&key(3), b"c").unwrap();
    assert_eq!(read(&other, 3).unwrap(), b"c");
    assert_eq!(read(&first, 2).unwrap(), b"b");
    drop(first);
    other.store_translation(&key(4), b"d").unwrap();
    assert!(!other.path_for(&key(4)).exists());
    drop(other);
    let again = Cache::open(&scratch.0).unwrap();
    for i in 1..=4 {
        assert_eq!(read(&again, i).unwrap(), [b'a' + i - 1]);
    }
}

#[test]
fn interrupted_index_commit_and_damaged_middle_row_preserve_neighbors() {
    let (scratch, cache, base) = ready("packed-index");
    for i in 1..=4 {
        cache.store_translation(&key(i), &[i; 8]).unwrap();
    }
    drop(cache);
    let path = base.with_extension("index");
    let mut rows = fs::read(&path).unwrap();
    rows[ROW + 33] ^= 1;
    rows.truncate(3 * ROW + 17);
    fs::write(&path, &rows).unwrap();
    let reader = Cache::open(&scratch.0).unwrap();
    assert_eq!(read(&reader, 1).unwrap(), [1; 8]);
    assert!(read(&reader, 2).is_none());
    assert_eq!(read(&reader, 3).unwrap(), [3; 8]);
    assert!(read(&reader, 4).is_none());
    assert_eq!(fs::read(&path).unwrap(), rows);
    reader.store_translation(&key(5), b"next").unwrap();
    drop(reader);
    assert_eq!(fs::metadata(&path).unwrap().len(), 4 * ROW as u64);
    let reopened = Cache::open(&scratch.0).unwrap();
    assert_eq!(read(&reopened, 5).unwrap(), b"next");
    assert_eq!(read(&reopened, 3).unwrap(), [3; 8]);
}

#[test]
fn damaged_data_falls_through_validation_and_can_be_repaired() {
    let (scratch, cache, base) = ready("packed-data");
    cache.store_translation(&key(1), b"good").unwrap();
    cache.store_translation(&key(2), b"next").unwrap();
    drop(cache);
    fs::write(base.with_extension("data"), b"bad!ne").unwrap();
    let cache = Cache::open(&scratch.0).unwrap();
    let valid = |bytes: &[u8]| (bytes == b"good").then_some(());
    assert!(cache.read_translation(&key(1), valid).is_none());
    assert!(read(&cache, 2).is_none());
    cache.store(&key(1), b"good").unwrap();
    cache.read_translation(&key(1), valid).unwrap();
    cache.store_translation(&key(1), b"good").unwrap();
    cache.store_translation(&key(2), b"next").unwrap();
    let path = cache.path_for(&key(1));
    drop(cache);
    fs::remove_file(path).unwrap();
    let reopened = Cache::open(&scratch.0).unwrap();
    reopened.read_translation(&key(1), valid).unwrap();
    assert_eq!(read(&reopened, 2).unwrap(), b"next");
}

#[test]
fn overflow_wrong_shard_oversize_and_exhausted_index_fail_closed() {
    for range in [
        Range {
            start: u64::MAX,
            size: 2,
        },
        Range {
            start: 0,
            size: MAX_BYTES + 1,
        },
    ] {
        assert!(Range::parse(&range.row(&key(1)), u64::MAX, 0).is_none());
    }
    let row = Range { start: 0, size: 1 }.row(&key(1));
    assert!(Range::parse(&row, 1, 1).is_none());
    let (scratch, cache, base) = ready("packed-full");
    cache.store_translation(&key(1), b"first").unwrap();
    drop(cache);
    let index = base.with_extension("index");
    let cap = MAX_ROWS * ROW as u64;
    OpenOptions::new()
        .write(true)
        .open(&index)
        .unwrap()
        .set_len(cap)
        .unwrap();
    let cache = Cache::open(&scratch.0).unwrap();
    cache.store_translation(&key(2), b"second").unwrap();
    assert_eq!(fs::read(cache.path_for(&key(2))).unwrap(), b"second");
    assert_eq!(read(&cache, 1).unwrap(), b"first");
    assert_eq!(fs::metadata(index).unwrap().len(), cap);
}
