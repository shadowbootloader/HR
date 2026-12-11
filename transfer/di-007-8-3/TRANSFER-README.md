# DI-007.8.3 transfer package

This directory holds an exact copy of one baseline commit and the eight audit documents written against it. It does not change that commit.

## Artifacts

| File | What it is |
| --- | --- |
| `SOURCE-SNAPSHOT.zip` | `git archive --format=zip b1f83b36cd8ac456728066505955cfd3c11d612d`. File contents are the blobs stored in git. The zip also contains directory entries; those are not git blobs. |
| `BASELINE-DIFF.patch` | `git diff --binary 5794c0da9198a16f200088dccea559831ede4ac9 b1f83b36cd8ac456728066505955cfd3c11d612d`. Full patch from the baseline's only parent to the baseline. |
| `DI-007-8-3-AUDIT-DOCUMENTS.zip` | `git archive --format=zip 8548940d4ea318461e8958eff2ff8b4901a0492d docs/di-007-8-3`. Eight files, plus two directory entries. |
| `MANIFEST.txt` | SHAs, file count, scan, and the commands that were run. It does not contain its own SHA-256. |
| `TRANSFER-README.md` | This file. |

## Verify

From this directory:

```text
sha256sum -c MANIFEST.sha256
```

`MANIFEST.sha256` is not part of the package. The sums are also written in `MANIFEST.txt`. Check those four files:

```text
sha256sum SOURCE-SNAPSHOT.zip BASELINE-DIFF.patch DI-007-8-3-AUDIT-DOCUMENTS.zip TRANSFER-README.md
```

Snapshot tree:

```text
unzip -l SOURCE-SNAPSHOT.zip
rm -rf /tmp/check-snapshot && mkdir /tmp/check-snapshot
unzip -q SOURCE-SNAPSHOT.zip -d /tmp/check-snapshot
cd /tmp/check-snapshot
git init
git config core.autocrlf false
git add -A
git write-tree
```

The written tree must equal `5f29938ea46a77878b1dace0df7c2642c54dc577`. File count of regular files must be 402, the same as `git ls-tree -r --name-only b1f83b36cd8ac456728066505955cfd3c11d612d | wc -l`.

Patch:

```text
git worktree add --detach /tmp/check-parent 5794c0da9198a16f200088dccea559831ede4ac9
git -C /tmp/check-parent apply --check BASELINE-DIFF.patch
```

Audit documents: unzip and `git hash-object` each file. The hashes are listed in `MANIFEST.txt` and must match `git ls-tree -r 8548940d4ea318461e8958eff2ff8b4901a0492d docs/di-007-8-3`.

## Limitations

The snapshot equals the baseline tree. Nothing was excluded. The connection string in `HR/appsettings.json` uses Windows trusted authentication and has no password. `AccountKey` in `MainWindow.xaml` is an icon name, not a credential.

`git apply --check` checks that the patch applies. It does not compile or run the application. No SQL command was run. `HR_TEST_SQL` was unset. `SqlServerFixture` was not run.

Directory entries inside the zips are not files in the git tree. `unzip -l` therefore reports more rows than 402 and 8.
