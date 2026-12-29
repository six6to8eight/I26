# The experimental branch

This fork (`six6to8eight/I26`) tries out new features before they are offered to I26 itself (`vahokif/I26`). Players test
them in **experimental builds**, published as pre-releases on the fork's Releases page; what proves itself goes upstream as
a pull request from its own feature branch.

## Branches

| Branch | What it is |
|---|---|
| `master` | upstream's `master`, mirrored; nothing of ours is committed to it |
| `feat/<name>`, `fix/<name>` | one feature or fix each, on upstream's `master`; a pull request upstream comes from these, never from `experimental` |
| `experimental` | upstream at the ci build it is based on, the feature branches under test merged in, and the experimental-only commit on top (below) |

`experimental` is rebuilt when it moves to a newer upstream ci build or takes or drops a feature, so it is force-pushed:
don't base work on it. Each release's exact source stays reachable from its tag.

The experimental-only commit, never offered upstream:

- **Network protocol** `36x101` (on the wire `36101`, `src/I76.Net/Protocol.cs`): upstream ci's protocol × 1000 + this
  build's number, so an experimental build joins only the same build, and a stock I26 gets an ordinary version mismatch
  instead of a game with different physics. This fork's numbers run from 101 (1-99 were used by other experimental builds
  on the same upstream protocol, which must never be taken for these). The number goes up whenever a release changes
  anything on the wire or in the simulation, and starts again at 101 when upstream's protocol changes.
- **User folder** `I26_experimental` (`game/project.godot`): its own settings, saves and logs, as its `shell.cfg` keys and
  save format differ from a stock build's. Saved car variants stay shared with the stock `I26` folder
  (`game/Scripts/Shell/SharedUserData.cs`).
- **macOS bundle identifier** `io.github.six6to8eight.i26experimental`, apart from the stock app's (and `tools/release.sh`'s
  check of it).
- **README notice** (`tools/release/README.txt`) and this file.
- **The release workflow** (`.github/workflows/experimental.yml`).
- **Updates from this fork's releases, binding** (three constants in `game/Scripts/Boot/UpdateCheck.cs`): `Repo` is
  `six6to8eight/I26`; `ExperimentalReleases` reads the versions below (pre-releases count; compared by date, then number,
  and only with each other); `EnforceRetirement` makes the check ask at every start even with Check for Updates off (which
  then only hides the "version X available" line), so a build a release has retired (below) cannot be played until it is
  updated. The update screen's **Update now** replaces the game in its folder from the release's zip and starts it again
  (`docs/playing.md`, Update check).

## Versions

    <upstream base>-exp.<YYYY.MM.DD>.<n>      e.g. ci-52-exp.2026.12.29.1, v0.15.0-exp.2027.01.10.1

- **Base**: the upstream build it is on: `ci-N` (upstream's `builds` workflow run N, a build of upstream `master`) or a
  release tag `vX.Y.Z`. The release notes give the base's full commit too, as ci builds are not tagged upstream.
- **Date and number**: the day it was released, and that day's release number from 1.
- The tag, the version the game shows (`<version> (<commit>)`), the README's first line and the zip names
  (`i26-<version>-<platform>.zip`) all use it. The update check compares it only with other experimental versions, so an
  experimental build is never offered a stock release, and a stock build (to which it is unreadable) never an experimental one.

## Making a release

1. Rebuild `experimental` on the chosen upstream base with the features under test; run the tests.
2. If anything on the wire or in the simulation changed since the last release, raise the protocol's build number in
   `Protocol.cs`, `tests/I76.Net.Tests/WireTests.cs`, `tools/release/README.txt` and above.
3. Push `experimental` and tag it with the version (`git tag <version>`; `git push origin experimental <version>`). The tag
   starts `.github/workflows/experimental.yml`, which builds the Windows, Linux, Linux arm64 and macOS zips with
   `tools/release.sh <version>` on GitHub's runners (artifacts kept 30 days).
4. Download the zips, check them, and publish them as a **pre-release** on the tag, with notes: the base and its commit, the
   protocol, what's new, what to test, and the known issues. Keep the zips' names (`i26-<version>-<platform>.zip`): Update now
   looks for its platform's by name.
5. **Retiring older builds**: a line `Minimum version: <version>` in the notes (on a line of its own) stops every build older
   than that version at its next start while online, with only Update now, the release page and Quit. Set it whenever a
   release changes the protocol (older builds could no longer join) or fixes something players must not keep; leave it out
   and older builds only see "version X available". A minimum newer than the release itself, or one that is not an
   experimental version, is ignored. The check reads the newest experimental release that is not a draft, so retire from
   the newest one; deleting a release makes the next newest the one read.
