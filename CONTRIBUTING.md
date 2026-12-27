# Contributing

How to build, test and try out Jaunt from source. To just use the plugin, see the [README](README.md).

## Prerequisites

- The game, run under Dalamud at least once: [XIVLauncher](https://goatcorp.github.io/) on Windows, [XIVLauncher.Core](https://github.com/goatcorp/XIVLauncher.Core) on Linux
- .NET 10 SDK
- Git, and Python 3 for `revert-check` and `mutant-triage`

Every project uses the `Buildingway.Build` MSBuild SDK ([buildingway-build](https://github.com/Cellar-Mander/buildingway-build), pinned in `global.json`) for the shared build settings and code style. The dev and release commands are the `buildingway` .NET tool ([buildingway-tools](https://github.com/Cellar-Mander/buildingway-tools)), pinned in `.config/dotnet-tools.json` with Stryker. Both come from GitHub Packages, which needs a GitHub token with `read:packages` even for public packages (`nuget.config` uses that feed for `Buildingway.*` only). The SDK is needed to load any project, so set the token before building, formatting or opening the solution, then install the tools once per checkout; they run the same on Linux and Windows:

```bash
gh auth refresh -s read:packages   # once
export NuGetPackageSourceCredentials_buildingway="Username=token;Password=$(gh auth token)"
dotnet tool restore
```

The build finds Dalamud at the launcher's default dev path; set `DALAMUD_HOME` to point it elsewhere:

| OS | Default Dalamud path |
|---|---|
| Windows | `%AppData%\XIVLauncher\addon\Hooks\dev\` |
| Linux | `~/.xlcore/dalamud/Hooks/dev/` |
| macOS (XIV on Mac) | `~/Library/Application Support/XIV on Mac/dalamud/Hooks/dev/` |

## Building

```bash
dotnet build
```

Output: `Jaunt/bin/x64/Debug/Jaunt.dll`. Commands are the same on every OS.

Warnings are treated as errors in every project, and `dotnet format` enforces the code style; both come from the `Buildingway.Build` SDK. A local `.editorconfig` would override its style rules.

## Testing

Game-independent logic lives in `Jaunt.Core` (plain `net10.0`, no Dalamud reference), so it can be tested anywhere:

```bash
dotnet test Jaunt.Core.Tests
```

CI runs these tests on Linux for pushes and PRs to `main`.

Mutation testing checks whether those tests would catch plausible faults: [Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/) makes small changes to `Jaunt.Core` and reruns the tests against each one. It runs in full on demand. It also runs on every PR that touches `Jaunt.Core` or its tests, but only on mutants in the code the PR changed; label the PR `mutation` for a full run, e.g. when it deletes or weakens tests. It is advisory, with no score threshold. On a PR, the check `mutation / mutation-check` shows red when a mutant on the changed lines survives or no test reaches it. That doesn't block the merge, and a maintainer can let the survivors through with the label `mutation-followup` and a re-run of that job. To run it locally (about a minute and a half), through `dotnet buildingway stryker`, which caps Stryker's concurrency and memory to fit the machine:

```bash
dotnet tool restore
cd Jaunt.Core.Tests && dotnet buildingway stryker
```

`--since:main` limits a local run to the files you changed and the mutants your changed tests cover, but only in a regular clone: in a git worktree Stryker diffs the main checkout instead.

Before merging a Core PR, check the PR run's summary for surviving mutants, which are the faults the tests missed, and for "no coverage" ones, whose line no test reaches. The full HTML and JSON reports are under `StrykerOutput/`, or in the `mutation-report` artifact in CI. `dotnet buildingway mutant-triage` lists them and records what became of each one:

```bash
dotnet buildingway mutant-triage run before        # full run, kept as "before"
dotnet buildingway mutant-triage list --context 3  # survivors and no-coverage mutants, each with a KEY
dotnet buildingway mutant-triage rerun Jaunt.Core/ConfigurationBase.cs
dotnet buildingway mutant-triage record KEY killed # or suppressed, follow-up or spec, with --note
dotnet buildingway mutant-triage run after
dotnet buildingway mutant-triage diff before after
dotnet buildingway mutant-triage summary before after   # outcome table for the PR description
```

`run` and `rerun` read their commands from `.claude/checks` (key=value), which isn't in the repo, so create it first. They refuse a Stryker command that doesn't go through `dotnet buildingway stryker`:

```
mutation_run=cd Jaunt.Core.Tests && dotnet buildingway stryker
mutation_rerun=cd Jaunt.Core.Tests && dotnet buildingway stryker --mutate "**/{name}"
spec=docs/design.md
```

Triage each one:

1. **Look for an input that tells the mutant apart from the code.** Read the mutant's change and think of an input on which the two give different results. Add it as a plain example test, as a new `InlineData` row where one fits; a throwaway script may try many inputs, but commit only the one that kills the mutant. For a no-coverage mutant, first write a test that reaches its line. Confirm the kill on that file alone: `dotnet buildingway mutant-triage rerun Jaunt.Core/ConfigurationBase.cs` (or `dotnet buildingway stryker --mutate "**/ConfigurationBase.cs"`).
2. **No such input means the mutant is probably equivalent.** That can't be proven in general, so say why in a suppression just before the code, naming only the mutator involved: `// Stryker disable once Equality : words are never empty, so space is never 0`. The reviewer confirms each reason.
3. **Check the behaviour against [the design](docs/design.md):**
   - stated there: a real gap, so the test stays;
   - not stated and not important, such as which way an exact rounding boundary falls: suppress it, or, where the mutant shows the code is redundant, simplify it in a follow-up task;
   - not stated but maybe important: ask in a PR comment.

A suppression covers every mutant of that kind in the code that follows it, so keep it narrow:

- Before a statement, it covers the whole statement, and for an `if`, a loop or a member, everything inside. Before a condition on its own line it covers only that condition. It also covers the condition's other mutants of that kind, such as `<` turned into `>`; the tests still catch those faults, but Stryker no longer checks that they do.
- Diff a full run's report against one from before the change with `mutant-triage diff before after`: a suppression should turn only the intended survivors, and that condition's other mutants of the same kind, into Ignored. It lists every mutant the tests caught before that is now ignored; confirm a condition's own with `record KEY suppressed --note <why>`, and narrow the comment for any other.

`stryker-config.json` sets one ignore rule for mutants: `ConfigureAwait`'s argument, since Jaunt.Core runs no code with a synchronisation context, so `true` and `false` behave the same. Add another only for code whose mutants can't matter, such as logging, and say why here.

It also tells local `--since` runs to ignore changes to test data, project files and lock files (`since.ignore-changes-in`). Without that, Stryker treats any non-C# file changed in the test project as touching everything and tests all mutants. CI doesn't use `--since`: PR runs test the mutants on changed lines, and manual and labelled runs test everything.

Mutation runs leave `ScalingTests` out (`test-case-filter`); the normal test run keeps it. It takes about as long as the rest of the suite, and mutants in static data run every test, so with it they hit Stryker's time limit. Stryker counts a timeout as caught, which hides survivors. `additional-timeout` adds 5 s to each mutant's limit for the same reason: tests run slower beside the other test runners than in the run Stryker times. Mutants only `ScalingTests` catches show as survivors, and the kill report and `mutant-triage redundant` see no kills by it.

### Adding and dropping tests

Every test should catch a fault no other test catches, or pin behaviour that [the design](docs/design.md) states:

- **Add** a test only when it kills a mutant no existing test kills, such as a survivor, or pins behaviour named in the design.
- **Simplify instead** when the mutant sits in code the design doesn't need: remove or simplify that code rather than writing a test to hold it in place.
- **Prefer a row** in an existing theory to a new method.
- **Drop** a test when it kills no mutant that another test doesn't also kill, and another test already pins the behaviour it checks. Find these with `dotnet buildingway mutant-triage redundant`, which reads the per-test kill data (each mutant's `killedBy`) in a full run's JSON report. A test that kills nothing is not chaff yet: its mutants may not compile, so check them first. Label a PR that drops tests `mutation`, so its run covers everything the dropped tests killed.

### Comparing readings of captured ads

When a change touches how ads are read (titles, addresses, opening times or tags), check it on the captured ads before opening the PR. Those ads hold far more shapes than the labelled corpus, and comparisons on them have caught faults the tests missed:

```bash
python3 tools/ad-readings/compare.py
```

It reads every captured ad with the parsers as they are at the merge-base with `origin/main` (`--base REF` for another commit) and as they are in this checkout, uncommitted edits included. Then it lists, for each parser, the ads it reads differently, with the old and new readings. It prints the first 20 per parser (`--limit N`) and writes them all to a JSON file. Check each change: is it one the PR means to make, and is the new reading right? Each run takes a few minutes. Both builds go through `run-guard` when it is installed.

The captures are not in the repository: they are the xivpf snapshots from the spike poller (`spikes/pf-vs-venues/captures/pf` in the main checkout, git-ignored) and the plugin's dev-build capture (`~/.xlcore/pluginConfigs/Jaunt/pf-capture`). `--captures DIR` (repeatable) reads those folders in their place. Without any, it says where it looked and stops. They are read once into one frozen list before either side runs, so snapshots that arrive during a run are in neither side. `python3 -m unittest discover -s tools/ad-readings` tests its freezing and diffing.

## Per-frame code

Code that runs on every frame, such as a window's `Draw` or a framework update handler, must not allocate: the garbage collector pauses to clean up after it, and the pauses show up as hitches in the game. LINQ, string interpolation into a `string`, lambdas that capture variables, boxing, `foreach` over an `IReadOnlyList` or `IEnumerable` (its enumerator is boxed) and `new` of a class all allocate. Dalamud's ImGui calls take `ImU8String`, so interpolating straight into one, as in `ImGui.SetTooltip($"…")` or `Scoped.Id($"…")`, doesn't. A `string` of 511 UTF-8 bytes or more is the exception: the bindings copy it into a buffer rented from `ArrayPool`, which can allocate, so keep a long fixed text, such as a help marker's, as a `Utf8Text` and pass its `Span`, and pass a long text that changes now and then, such as a listing's About, through a `Utf8Slot`, and cut text that only needs a glimpse, such as a link's address in its tooltip (`WebLinks.ShownAddress`). Some Dalamud helpers allocate on every call: `ImRaii.PushId`, `PushStyle`, `PushColor`, `Disabled` and `PushIndent` (use `Scoped` instead), `IFontHandle.Push` (use `HeldFont`), and `ImGuiComponents.HelpMarker` (use `ConfigWindow.HelpMarker`). `ImRaii.Child` and `Popup` don't.

Work out text and lists once, when what they show changes, and draw the kept result: the listing browser formats status lines, day headings and the detail pane once per list rebuild (only when what it lists can change), not per frame. Mark each place draw code fills such a cache with `AllocationWatch.Filled()`.

Keep per-frame logic in `Jaunt.Core`, with the Dalamud side only passing values in and drawing the result, as the browser's row marks do with `EntryMarks.Has`. There a test can check it allocates nothing on Linux CI: add a case to `PerFrameAllocationTests` that runs the method for many frames, as `EntryMarksDoNotAllocatePerFrame` does. Run the frames through a path that reaches each branch, or an allocation in the branch it skips goes unnoticed. The windows themselves are checked in-game by the self-test step "draw without allocating" ([docs/smoke-test.md](docs/smoke-test.md)).

## Checking workflows

Every PR runs the Workflow lint workflow: [actionlint](https://github.com/rhysd/actionlint) (with shellcheck on `run:` scripts) and [zizmor](https://docs.zizmor.sh) for security issues. To run them locally, install both (and shellcheck), then from the repo root:

```bash
actionlint && zizmor .
```

Pin each action to a full commit SHA with its version in a comment, as Dependabot updates them that way. Give each workflow a `permissions:` block, and a job that needs more its own. Check out with `persist-credentials: false` unless a later step pushes with git. The Tests, PR build, PR size and Workflow lint jobs (and the release's Dalamud install) come from [buildingway-ci](https://github.com/Cellar-Mander/buildingway-ci), pinned by SHA and bumped by Dependabot; change them there. A zizmor finding you accept goes in its `workflow-lint.yml` with the reason.

## Untrusted input

Text from other players or the game (chat, names, addon strings) and settings text the user types are untrusted. Processing either must stay linear in its length, so no backtracking regex. New user-configurable lists and text fields need a cap. A PR that touches either says so under Risk in its description and says how those two points hold. The PR template asks the same, but agent-written PR bodies skip it.

## Testing in-game

Dalamud loads the plugin from one dev folder outside every checkout (override with `JAUNT_DEV_DIR`):

- Windows: `%AppData%\XIVLauncher\devPlugins\Jaunt`
- Linux: `~/.xlcore/devPlugins/Jaunt`

Any checkout or worktree can deploy to it, but only one at a time: deploying claims the folder, and other checkouts are refused until the claim is released, so a build under test is never overwritten.

```bash
dotnet buildingway dev-plugin deploy [task-ref]   # build this checkout, claim the folder, copy the plugin in
dotnet buildingway dev-plugin status              # who holds the folder, on which branch and commit
dotnet buildingway dev-plugin release             # done testing: free the folder for other checkouts
```

`deploy` refuses code that hasn't been tested. Code that isn't pushed, or that CI hasn't run on, needs `--tested "<what you ran>"`; pushed code whose CI build or tests are still running or didn't pass needs `--without-ci`. Documentation-only changes need neither.

The checkout holding the claim can redeploy as often as it likes. A claim left behind by an abandoned session is cleared with `release --force`, which only you can run: a project hook blocks agents from it.

One-time setup:

1. `/xlsettings` → Experimental → add the dev folder's `Jaunt.dll` to Dev Plugin Locations (and remove any location inside a checkout). The game sees Windows paths; on Linux it runs under Wine, where `Z:` is the root of the Linux filesystem:
   - Windows: `%AppData%\XIVLauncher\devPlugins\Jaunt\Jaunt.dll`, with `%AppData%` replaced by what `echo %AppData%` prints in Command Prompt (usually `C:\Users\<you>\AppData\Roaming`, but the profile folder can differ from your account name)
   - Linux: `Z:\home\<you>\.xlcore\devPlugins\Jaunt\Jaunt.dll`
2. `/xlplugins` → Dev Tools → Installed Dev Plugins → enable Jaunt.

`/jaunt` opens the venue list and `/jaunt config` (or the plugin installer's settings button) the settings window. `/xllog` shows the plugin log, which starts with the loaded build's commit, e.g. `Jaunt 0.0.0.1+60d7b0d… loaded`.

[docs/smoke-test.md](docs/smoke-test.md) is the in-game checklist; its Self-tests section says which checks run from Dalamud's self-test window.

## Releasing

A release is the plugin's `<Version>` in `Jaunt/Jaunt.csproj` (four numbers, e.g. `0.1.2.0`), published from the tag `v<Version>`. Installs see it once `repo.json` on `main` points at it. `dotnet buildingway release` and `.github/workflows/release.yml` do the mechanical steps:

1. Check that `CHANGELOG.md`'s Unreleased section covers every user-facing change. The Changelog check flags PRs that change plugin code without an entry; label a PR `no-changelog` when users won't notice it.
2. From a clean checkout, with `gh` signed in:

   ```bash
   dotnet buildingway release prepare 0.1.2.0
   ```

   It makes branch `release-prep/v0.1.2.0` from `origin/main`, sets `<Version>`, dates the Unreleased entries, builds, runs the tests and opens the PR. In the PR, check the list of changes since the last release (⚠ marks plugin code changes with no CHANGELOG entry) and any note that your local Dalamud differs from the one CI builds against (see below). Then add the version's saved files before merging. Merging publishes nothing.

   Its test run also writes the settings, listing cache and image index this version saves, with made-up data, to `Jaunt.Core.Tests/Fixtures/saved-files/<version>/`. Commit them to the branch and push, then merge; until then the PR's Tests check fails. From then on `OlderReleasesTests` checks that every later version still loads them, so never change a released version's files. If main changes what is saved after this PR merges but before you publish, delete the folder and run the tests again to write it anew. If this version saves something new, the tests ask for it in `SavedFilesSample` first.

   ```bash
   git add Jaunt.Core.Tests/Fixtures/saved-files && git commit -m "Keep the files 0.1.2.0 saves" && git push
   ```
3. Optionally, put it out for testing first (see [Testing builds](#testing-builds)).
4. Publish it:

   ```bash
   dotnet buildingway release publish 0.1.2.0
   ```

   This runs the Release workflow on `main` (also under Actions → Release → Run workflow, channel `stable`). It runs the tests and stops if any fail, then tags `main` `v0.1.2.0`, builds, creates the GitHub release with the version's CHANGELOG section as its notes (also put as plain text in the manifest, for the plugin installer's Changelogs), and opens a PR titled "Update repo.json for v0.1.2.0". It refuses if `v0.1.2.0` exists or if Unreleased has entries, which would be left out of the notes: move them under the `## 0.1.2.0` heading in a PR first.
5. Check that PR's version and download links, then merge it. The workflow starts the required checks on it itself; the PR's own runs may wait under "Approve and run workflows", which merging doesn't need.
6. Check what installs get (raw.githubusercontent.com caches `repo.json` for a few minutes, so a just-merged PR can still show the old version):

   ```bash
   dotnet buildingway release verify 0.1.2.0
   ```

### Testing builds

A testing build is offered only to installs that opt in: in `/xlsettings` → Experimental, tick "Get plugin testing builds", then in the plugin installer's Installed Plugins tab (`/xlplugins`) right-click Jaunt and select "Receive plugin testing versions". Other installs stay on the stable release. Once `main`'s `<Version>` is above the last release (step 2):

```bash
dotnet buildingway release publish 0.1.2.0 --testing
```

The workflow (channel `testing`) also runs the tests first, then tags `main` `v0.1.2.0-rc1`, creates a prerelease and opens the `repo.json` PR. That PR sets only the testing fields (`TestingAssemblyVersion`, `TestingDalamudApiLevel`, `DownloadLinkTesting`, `TestingChangelog`); check that the stable fields are unchanged, then merge it and check it with `dotnet buildingway release verify 0.1.2.0-rc1`. Its notes are the version's CHANGELOG section with any Unreleased entries above it.

The first build can go out for testing before any stable release. With no `repo.json` on `main` yet, the PR creates it with one entry marked `IsTestingExclusive`, which only installs with "Get plugin testing builds" ticked see. It has the testing fields and no stable download links. Installing it from the Available Plugins tab opts that install in to testing versions, so it gets later testing builds without the right-click step. The first stable release replaces the entry, as it does any testing build.

Dalamud updates an install only to a higher version than it has, so each testing build needs its own `<Version>`: one already out for testing is refused. To fix something found in testing, merge the fix to `main` as usual (its CHANGELOG entry goes under Unreleased), then bump the fourth number and publish that:

```bash
dotnet buildingway release prepare 0.1.2.1
dotnet buildingway release publish 0.1.2.1 --testing
```

As `0.1.2.0` was never released as stable, `prepare` renames its CHANGELOG section to `## 0.1.2.1` with today's date and moves the Unreleased entries into it, so the one section lists everything since the last stable release. Release the last testing build's version as stable (`dotnet buildingway release publish 0.1.2.1`); `0.1.2.0` itself is never released as stable. The stable release (step 4) removes the testing fields, so opted-in installs move to it too. A testing build is refused while an unmerged stable `repo.json` PR is open, since it would replace it.

### Other ways to publish

Pushing a tag by hand (`git tag v0.1.2.0 <commit> && git push origin v0.1.2.0`, or `v0.1.2.0-rc1` for a testing build) also publishes that commit, skipping the workflow's checks. A test tag such as `v0.1.2.0-test1` makes a prerelease and pushes `repo.json` to the `release-test` branch instead of opening a PR; delete both afterwards:

```bash
gh release delete v0.1.2.0-test1 --cleanup-tag --yes && git push origin --delete release-test
```

CI builds against a pinned Dalamud (`.github/dalamud.env`), while the launcher updates your local one by itself. When `prepare` notes that they differ and you've tested with the newer one, move the pin as that file's comment describes.

## New repository setup

Once, after creating the repository from the template. GitHub settings aren't files, so the template can't carry them.

1. Build once (`dotnet build`) and commit the `packages.lock.json` files it creates.
2. Fill in `<Description>` and `<Tags>` in `Jaunt/Jaunt.csproj`, and add `Jaunt/images/icon.png` (square, at least 64x64) before the first release.
3. Give the repository read access to each Buildingway package, or CI can't restore it: on GitHub, for each of the `Buildingway.Build` and `Buildingway.Tools` packages, open the package's settings → Manage Actions access → Add repository → this repository, role Read.
4. Settings → Actions → General → Workflow permissions: read, and tick "Allow GitHub Actions to create and approve pull requests", for the `repo.json` PR.
5. Create the labels the workflows read: `no-changelog`, `mutation` and `mutation-followup`.
6. Add a ruleset on `main`: require a pull request, block deletion and force pushes, and require the status checks `test / test`, `pr-build / build`, `pr-size / size`, `lint / actionlint` and `lint / zizmor`. Leave `test / revert-check`, Changelog and Mutation out: they are advisory, also when `mutation / mutation-check` shows red.
7. Move the Dalamud pin in `.github/dalamud.env` to the Dalamud you test with, as its comment describes.

## License

Jaunt is licensed under AGPL-3.0-or-later (see [LICENSE.md](LICENSE.md)). By contributing, you agree that your contributions are licensed the same way.
