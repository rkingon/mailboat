# Contributing

```sh
dotnet build
dotnet test --project tests/Mailboat.Tests       # renderer, rules, generator: seconds
dotnet test --project tests/Mailboat.Cli.Tests   # packs, installs and runs the tool on a scaffolded app: half a minute
```

To try the sample: `dotnet run --project src/Mailboat.Cli -- dev --project samples/Mailboat.Sample`.

To try a build of your own in another project, pack it to a folder that project's `nuget.config` names as a source, at a
version no other pack had (NuGet caches a version forever):

```sh
dotnet pack -c Release -p:Version=0.1.0-dev.$(date +%s) -o <your-feed>
```

- **A rule** is a descriptor in `src/Mailboat.Analyzers/Rules.cs`, a test that it fires and one that it doesn't in
  `AnalyzerTests`, and a section in [rules.md](rules.md), which `explain` prints. A test holds the titles and messages.
- **The sample's snapshots** are in `tests/Mailboat.Tests/__emails__`; `MAILBOAT_ACCEPT=1` rewrites them. A change to them is
  a change to what every user sends: read it.
- **Public API** is in each package's `PublicAPI.Unshipped.txt`. A build says what's missing.
- **A change** users would notice adds `.keybump/<slug>.md` (`dotnet keybump add`); never edit `CHANGELOG.md`.

## A release

A push to `main` with notes waiting opens or rebuilds a **Release x.y.z** pull request. Write its opening paragraph in
`CHANGELOG.md`, where it says `TODO(keybump)`, and merge it: that publishes every package from the merge's commit, then
tags it. Nothing is tagged or pushed to nuget.org by hand.

Before merging one, move each `PublicAPI.Unshipped.txt`'s entries into its `Shipped` in a pull request of their own.

## In real clients

No test here opens a mail client. After a change to a primitive or to what the pipeline writes, `export` the sample and
look at it, sent and forwarded, in Outlook on Windows (its Word engine), Gmail on the web and on a phone, and Apple Mail
in both schemes.
