# Working on MimirConformanceTests

This repository tests the Mimir file server and MimirCLI, the program that runs
it, against their own READMEs, the RFCs they name, and foreign clients. The code
under test is not here. It is in the submodule `libs/MimirCLI`, with Mimir,
Hermod and Styx inside. Use English for code, comments, documentation and commit
messages.

## Find the right file

| Area | Where |
| --- | --- |
| What the server promises | `libs/MimirCLI/README.md`, `libs/MimirCLI/libs/Mimir/README.md` |
| Targets, scenario, HTTP, WebDAV and SSH helpers | `src/MimirConformance.Core/` |
| Own probes: HTTP API, WebDAV, between protocols, the program | `conformance/*.Tests/` |
| Foreign clients and test suites | `interop/*.Tests/`; their containers in `interop/clients/` and `interop/reference-servers/` |
| Known and accepted litmus results | `interop/reference-servers/expected/` |
| Software built from source, with its pinned commit | `externals.json`, `tools/` |
| Findings, open and fixed | [FINDINGS.md](FINDINGS.md) |
| Concept, test layers (L1 to L5), milestones, decisions | [PLAN.md](PLAN.md) |
| How to set up and run everything | [README.md](README.md) |

## Build and test

You need the .NET 11 SDK, Node.js 22.18 or newer (Mimir's frontend) and the
OpenSSH client.

```sh
git submodule update --init --recursive
dotnet build MimirConformanceTests.slnx -c Release
dotnet test MimirConformanceTests.slnx -c Release --no-build --filter "TestCategory!=WSL&TestCategory!=Docker&TestCategory!=KnownIssue"
```

- The last line is the gate. CI runs it on Windows and on Debian. The nightly
  runs every category on Ubuntu.
- `MIMIR_TARGETS` picks the targets: `mimir-inproc`, `mimir-inproc-tls`,
  `mimir-cli`, separated by commas.
- `TestCategory=KnownIssue` runs the tests of open findings. They are expected
  to be red.
- `WSL` needs Linux with the peers built there, `Docker` a running daemon. No
  test starts the daemon.
- Servers under test take a free port. Never give them a fixed one: other suites
  run on the same machine.

## Rules to keep

- **The specification decides**, not what Mimir does today and not what another
  server does. Name the README sentence or the RFC section in the test's
  description.
- **Do not fix the server here**, and do not work around a defect in a test. A
  defect becomes an entry in FINDINGS.md, with a test that asserts what the
  specification says and carries `[Category(TestCategories.KnownIssue)]`. The fix
  belongs in Mimir, MimirCLI or Hermod.
- **When a finding is fixed**, raise the pin, remove the category so that the
  test joins the gate, and mark the entry as fixed with the commit. The entry
  stays.
- **Know what would make a test red.** Before blaming Mimir, try the same against
  another server. Look at what arrived through a second way in, not only at what
  the client says.
- **A failure that comes and goes is a finding.** Find out whether the test or the
  server is at fault before you repeat the run, add a retry or raise a timeout.
- **A test that cannot run is skipped and says why.** It never passes.
- **Each finding says how it was measured**: the commit, the system, the client's
  version. What was only read in the code or concluded is marked as such. Correct
  an entry that was wrong, and say so in it.
- **No FISH, no legacy SCP** (`scp -O`). That is decided (PLAN.md, section 7).
  Midnight Commander is tested over `sftp://`.
- **Clone other repositories to `~/libs/<name>`**, never into this one, at the
  commit `externals.json` pins.
- **Do not raise a submodule by accident.** Moving `libs/MimirCLI` is a change of
  its own, with a full run and new measurements of the open findings.
- **Shared build settings stay in `build/CommonTestSettings.props`.** A
  `Directory.Build.props` in the root would be imported into the code under test.
- **Shell scripts have LF line endings** and run in `sh` on Debian.
- **Firewall rules, trusted certificates and installed packages are the user's to
  change.** Say what is missing and give the command.

## Style

Follow the code around you: framework type names (`String`, `Int32`, `Boolean`),
aligned columns, `#region` blocks, one public type per file, and the Apache 2.0
header in every source file. Test names say what holds:
`ALoginRemoved_EndsItsSession_AndItsUpload`.

## Prepare the change

- Run the gate. For a change in `src/`, that means all of it, on Windows and on
  Linux where you can.
- For a change that touches a foreign client, run that client's tests too.
- Update README.md (state, project table), PLAN.md (progress) and FINDINGS.md
  when what they say has changed.
- Commit and push only when asked. There are three remotes: `origin`, `git1` and
  `git2`.
- State which checks you ran and which you left out.
