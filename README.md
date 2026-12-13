# Mimir Conformance Tests

[![CI](https://github.com/Vanaheimr/MimirConformanceTests/actions/workflows/ci.yml/badge.svg)](https://github.com/Vanaheimr/MimirConformanceTests/actions/workflows/ci.yml)
[![Nightly](https://github.com/Vanaheimr/MimirConformanceTests/actions/workflows/nightly.yml/badge.svg)](https://github.com/Vanaheimr/MimirConformanceTests/actions/workflows/nightly.yml)

Conformance and interoperability tests for **Mimir**, the file server of
[MimirCLI](https://github.com/Vanaheimr/MimirCLI) — its HTTP API, and as they
arrive its WebDAV and SFTP front-ends over one virtual file system —
judged against the RFCs and against independent open-source clients, test
suites and reference servers, not against Mimir itself.

Same shape as the sibling suites (DNS, NTS, SSH, SMTP, HTTP/1…3, XMPP):
MimirCLI is a git submodule under `libs/` (carrying Mimir, Hermod and Styx),
and the tests build against exactly the pinned revisions.

> **State (2026-12-13, MimirCLI `2b9514c`, Mimir `c8a7cc9`):** milestone M0
> begun. 262 conformance tests of the HTTP API against Mimir in process (plain
> HTTP and TLS): 250 pass, 12 fail on four findings, [A-1 to A-4](FINDINGS.md).
> In short: a 401 for a browser carries no challenge (RFC 9110 §15.5.2),
> `If-Unmodified-Since` is ignored on PUT (§13.1.4), three kinds of path
> refusal answer in plain text instead of the API's JSON, and error messages
> name the path inside the mount. The litmus self-test passes against the
> Apache `mod_dav` reference (106 of 106, with its 3 warnings on record).
> Catalogue, test layers and milestones: [PLAN.md](PLAN.md).

## Clone

```powershell
git clone --recurse-submodules https://github.com/Vanaheimr/MimirConformanceTests.git
```

Software the tests build from source is cloned into `~/libs/<name>`, never
into this repository (see [PLAN.md §4.7](PLAN.md#47-externals-cloned-from-source)).

## Run

All commands are run from the root of the clone. The first build runs `npm ci`
and webpack for Mimir's frontend, so Node.js 22 or newer has to be on the PATH.

```powershell
dotnet test MimirConformanceTests.slnx --filter "TestCategory!=WSL&TestCategory!=Docker&TestCategory!=KnownIssue"
```

is the gate CI runs: the conformance tests against Mimir in this process, on
plain HTTP and on TLS (`MIMIR_TARGETS=mimir-inproc` or `mimir-inproc-tls` picks
one). `TestCategory=KnownIssue` runs the tests of the open findings.

The interop tests need Linux - WSL on Windows (`MIMIR_WSL_DISTRO` picks the
distribution) - with Docker in it, and litmus built there once:

```powershell
wsl -e sh tools/clone-externals.sh litmus
```

```powershell
wsl -e sh tools/build-litmus.sh
```

```powershell
dotnet test interop\MimirInterop.WebDav.Tests
```

starts the reference servers of `interop/reference-servers/docker-compose.yml`
in Linux and runs litmus against them.

## Layout

| Path | What |
|------|------|
| `src/MimirConformance.Core/` | targets (`IMimirTarget`, Mimir in process), the seeded `Scenario`, the HTTP API as the README describes it, raw HTTP, the Linux peer runner, the litmus parser |
| `conformance/MimirConformance.HttpApi.Tests/` | the HTTP API against its README and RFC 9110, 6265bis, 6266/8187, 6585, 6797 |
| `interop/MimirInterop.WebDav.Tests/` | litmus against the reference servers; against Mimir from M1 |
| `interop/reference-servers/` | Docker Compose: Apache `mod_dav`, and the expected reference results |
| `tools/` | cloning and building the externals, running litmus |
| `libs/MimirCLI/` | the code under test, submodule (Mimir, Hermod, Styx inside) |

## License

Apache License 2.0 — the full text is in [LICENSE](LICENSE), and every source
file carries the matching header. © 2010-2026 GraphDefined GmbH.

The code under test — MimirCLI and Mimir in `libs/` — keeps its own license,
the GNU Affero General Public License v3.0.
