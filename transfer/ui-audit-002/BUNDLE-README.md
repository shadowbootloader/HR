# HR baseline bundle

This is a git bundle of commit `b1f83b36cd8ac456728066505955cfd3c11d612d` and every ancestor. It is commit objects and their trees and blobs, not a source zip.

The only head inside the bundle is `refs/heads/baseline-b1f83b3`.

| Check | Expected |
| --- | --- |
| Commit | `b1f83b36cd8ac456728066505955cfd3c11d612d` |
| Parent | `5794c0da9198a16f200088dccea559831ede4ac9` |
| Tree | `5f29938ea46a77878b1dace0df7c2642c54dc577` |
| Files in that tree | 402 |
| Commits reachable | 161 |
| Root commit | `1ca2547dbffefc44eb59f26055885ac076cbe9fe` |
| Shallow | false |
| Bundle size | 1639224 bytes |
| SHA-256 | `c54fc55d4b13e857103fe00b648254c1ecd999beb92260fe4919b1b5b3984a81` |

The bundle records a complete history. `git bundle verify` reports that the bundle is okay and lists `refs/heads/baseline-b1f83b3`. Untracked files, ignored files, local git config, and database files are not in a bundle. The committed tree has no `.mdf`, `.ldf`, `.bak`, or `.env` file.

## Check the file

From this directory:

```
sha256sum -c SHA256SUMS.txt
git bundle verify HR-b1f83b3.bundle
git bundle list-heads HR-b1f83b3.bundle
```

## Clone

The bundle has no `master` head, so a plain clone leaves `HEAD` unborn until the bundled branch is checked out. Clone that branch directly:

```
git clone -b baseline-b1f83b3 HR-b1f83b3.bundle hr-baseline
cd hr-baseline
git cat-file -t b1f83b36cd8ac456728066505955cfd3c11d612d
git rev-parse b1f83b36cd8ac456728066505955cfd3c11d612d^
git rev-parse 'b1f83b36cd8ac456728066505955cfd3c11d612d^{tree}'
git ls-tree -r --name-only b1f83b36cd8ac456728066505955cfd3c11d612d | wc -l
git rev-list --count b1f83b36cd8ac456728066505955cfd3c11d612d
git rev-list --max-parents=0 b1f83b36cd8ac456728066505955cfd3c11d612d
git rev-parse --is-shallow-repository
git fsck --full
```
