# Mimir Conformance Tests — Plan

Conformance and interoperability tests for **Mimir**, the file server of
[MimirCLI](https://github.com/Vanaheimr/MimirCLI), judged against the RFCs and
against independent open-source implementations, not against Mimir itself.

Same shape as the sibling suites (DNS, NTS, SSH, SMTP, HTTP/1…3, XMPP): the
code under test is a git submodule under `libs/`, the tests build against
exactly the pinned revision, and every check is either a requirement of a
specification with its section in the test description, or an interop result
against an independent implementation.

---

## 1. What is under test, and what is not

Mimir is one virtual file system (VFS) with several front-ends:

```
              ┌───────────── peers (this repository) ─────────────┐
              │ browsers  curl  litmus  davfs2  rclone  sftp  lftp │
              └──────┬─────────┬──────────┬────────────┬──────────┘
                     │         │          │            │
              HTTP API   WebDAV (RFC 4918)   SFTP v3
              /api       /dav                keys, one-time passwords
                     │         │          │            │
              ┌──────┴─────────┴──────────┴────────────┴──────────┐
              │ Mimir: FileSystemView per login → VirtualFileSystem│
              │ logins · groups · mounts · grants · LocalStorage   │
              └────────────────────────────────────────────────────┘
                          Hermod: HTTP · TLS · SSH · SFTP
```

**Under test here:** what Mimir adds on top of Hermod — the mapping of each
protocol onto the VFS, its rules (made-up directories are read-only, invisible
mounts are `NotFound`, no cross-mount moves, no links followed, `VirtualPath`
refusals), authentication and throttling per protocol, and the consistency of
all front-ends with one another.

**Not under test here:** HTTP/1.1, HTTP/2, HTTP/3, TLS, SSH transport and the
SFTP wire format as such. Those belong to Hermod and are covered by
`HTTP1ConformanceTests`, `HTTP2ConformanceTests`, `HTTP3ConformanceTests` and
`SSHConformanceTests` (which already runs SFTP against OpenSSH, Paramiko,
AsyncSSH, pkg/sftp, MINA, JSch, Russh, libssh, wolfSSH …). Where a finding
here turns out to be Hermod's, it is filed there.

**Which suite does a test belong to?** As in the SSH suite: a test that needs
nothing but code (unit, loopback between Mimir and a .NET client) belongs in
`libs/Mimir/MimirTests` and must stay hermetic. A test that needs software the
machine provides — WSL, a FUSE mount, a Python package, a Docker image, a
Windows service — belongs here. Own RFC probes written in C# that need no
foreign software but are written *from the RFC* rather than from Mimir's code
also live here, in `conformance/` (as in the SMTP suite).

## 2. Where Mimir stands, and what follows from it

At `1aa24f4` (2026-12-29) MimirCLI has all this suite waits for: the HTTP API with a browser frontend,
share links and letter boxes, WebDAV, SFTP, sync and replication, a trash, passkeys and the
administration in the browser. (FISH is not pursued here — §3.4.) What follows was written at its
phase 3 (2026-12-13), when WebDAV, SFTP and sync were still to come.

Consequences for this suite:

1. **Test first.** The WebDAV and SFTP tests can be written before Mimir
   speaks those protocols, because every test runs against a *target*
   (§4.2) — and reference servers are targets too. A test that passes against
   Apache `mod_dav`, `rclone serve` and SFTPGo, and fails against Mimir, is a
   finding; a test that fails against every reference is a bug in the test or
   a disputed reading of the RFC, and is reviewed before it ever reaches Mimir.
2. **The HTTP API is testable today** (REDbot, testssl.sh, ZAP baseline,
   Playwright), so milestone M0 has real work against real Mimir.
3. Each later milestone switches on when the corresponding Mimir phase lands.

## 3. Candidate catalogue

Priority: **A** = core, do it in the milestone the protocol lands;
**B** = valuable, next round; **C** = optional / only if a decision in §7
goes that way. "Driven via" follows the SSH suite's `PeerPlatform`:
*Win* = native Windows process, *Linux* = WSL locally and Debian in CI,
*Docker* = container (reference servers, FUSE in CI).

### 3.1 WebDAV — server test suites

| Project | License | What it checks | Driven via | Prio |
|---|---|---|---|---|
| [litmus](https://github.com/notroj/litmus) (Joe Orton, neon) | GPL-2 | The classic RFC 4918 compliance suite: `basic`, `copymove`, `props`, `locks`, `http`. Built from source into `~/libs/litmus`; TAP-like output parsed per sub-test | Linux | **A** |
| rclone `fstests` (`backend/webdav` with `-remote`) | MIT | Generic remote-file-system conformance: listing, mtime, sizes, hashes, special characters, overwrite, purge, ~200 sub-tests. Same suite for SFTP (§3.3) | Linux / Win | **A** |
| `rclone test info --all` | MIT | Which characters, name lengths, case sensitivity and Unicode normalisation a remote accepts — checks `VirtualPath`'s rules from outside | Linux / Win | **A** |
| [REDbot](https://github.com/mnot/redbot) | MIT | HTTP resource linter: validators, `ETag`, `Last-Modified`, `Range`, conditional requests, caching headers — on `GET` of WebDAV resources and of `/api/v1/files` | Linux | B |
| [davtest](https://github.com/cldrn/davtest) | GPL-3 | Uploads executable types and checks whether they are executed / served as such (Mimir must serve everything as inert download) | Linux | B |
| [smashbox](https://github.com/owncloud/smashbox) (CERN/ownCloud) | AGPL | End-to-end sync scenarios (conflicts, concurrent edits) — only meaningful if Mimir speaks the ownCloud sync dialect | Linux | C |
| Apple CalDAVTester | Apache-2 | CalDAV/CardDAV only — out of scope unless Mimir grows calendars | — | — |

### 3.2 WebDAV — clients

| Client | License | Why | Driven via | Prio |
|---|---|---|---|---|
| curl | MIT-like | Hand-written probes (`PROPFIND`, `MKCOL`, `COPY`, `MOVE`, `LOCK`, `If:` headers) for edge cases litmus lacks | Win + Linux | **A** |
| cadaver (neon) | GPL | Scriptable command-line client, class-2 locking, `propget`/`propset` | Linux | **A** |
| davfs2 | GPL | Mount through FUSE (or coda), uses `LOCK`, caches with `ETag`; basis for §4.4 L4 | Linux / Docker | **A** |
| GVfs (`gio` CLI) | LGPL | GNOME's backend behind Nautilus, Thunar, Nemo: `gio list/copy/move/info dav://` | Linux | **A** |
| rclone `webdav` backend (`vendor=other`, `owncloud`) | MIT | Most-used sync/copy CLI; `owncloud` vendor exercises `X-OC-Mtime` and checksums | Win + Linux | **A** |
| WinSCP (`winscp.com /script`) | GPL | Windows' most-used open-source client for WebDAV *and* SFTP *and* SCP; fully scriptable | Win | **A** |
| Windows WebClient (mini-redirector, `net use`) | proprietary, built-in | Not open source, but the client every Windows user meets; strict on `LOCK`, `OPTIONS`, Basic-only-over-TLS, `Win32*` properties. Kept because it breaks servers others accept | Win | **A** |
| KIO (`kioclient6 ls/cat/copy webdavs://`) | LGPL | KDE's backend behind Dolphin and Krusader; runs headless with `QT_QPA_PLATFORM=offscreen` | Linux | B |
| Cyberduck CLI (`duck`) | GPL | Independent Java/.NET implementation, Windows and Linux | Win + Linux | B |
| Python `webdav4` (fsspec), `webdavclient3` | MIT | Library clients many tools embed | Win + Linux | B |
| Go `gowebdav` | BSD | Used by many Go tools | Win + Linux | B |
| JS `webdav` (npm, perry-mitchell) | MIT | The common Node/browser WebDAV library | Win + Linux | B |
| Java `sardine` | Apache-2 | JVM ecosystem | Win + Linux | C |
| LibreOffice headless (`soffice --convert-to` on a `davs://` URL) | MPL | Real-world `LOCK`/`UNLOCK` with timeouts | Linux | C |
| `nextcloudcmd` / `owncloudcmd` | GPL | Sync clients — need ownCloud/Nextcloud endpoints (`status.php`, OCS capabilities, `remote.php/dav`) | Linux | C |
| Joplin terminal app | AGPL | Example of the many apps that sync via WebDAV (Joplin, Zotero, KeePassXC, Floccus …) | Linux | C |

### 3.3 SFTP / SCP — clients

The SFTP wire protocol is Hermod's and already tested in `SSHConformanceTests`;
here the same clients are used as **probes of the VFS behind SFTP**.

| Client | License | Why | Driven via | Prio |
|---|---|---|---|---|
| OpenSSH `sftp -b` | BSD | The reference client; batch mode, `posix-rename`, `statvfs`, `hardlink`, `fsync`, `limits` | Win + Linux | **A** |
| OpenSSH `scp` (default = SFTP since 9.0) | BSD | Recursive copies, `-p` time preservation | Win + Linux | **A** |
| rclone `sftp` backend + `fstests` | MIT | Same generic suite as for WebDAV → one result table for both protocols | Win + Linux | **A** |
| sshfs (libfuse; maintained again since 3.7.5, 2025) | GPL | Mount; basis for §4.4 L4 | Linux / Docker | **A** |
| lftp (`lftp -c 'open sftp://…'`) | GPL | Independent implementation, mirror mode | Linux | **A** |
| PuTTY `psftp -b`, `pscp` | MIT | Independent implementation, native on Windows | Win | **A** |
| WinSCP | GPL | Windows; SFTP and SCP modes | Win | **A** |
| curl `sftp://` (libssh2 or libssh build) | MIT | Library implementation behind many tools | Win + Linux | B |
| GVfs `sftp://`, KIO `sftp://` | LGPL | File managers | Linux | B |
| Paramiko, AsyncSSH, Go `pkg/sftp` | LGPL/EPL/BSD | Libraries; the SSH suite's JSON-contract drivers can be reused | Win + Linux | B |
| Midnight Commander `sftp://` (sftpfs, libssh2) | GPL | Daily tool; the simplest way mc reaches Mimir once SFTP lands. TUI, driven through tmux (§4.11) | Linux | **A** |
| OpenSSH `scp -O` (legacy SCP), WinSCP SCP mode | BSD/GPL | Need a remote `scp -t/-f` (and WinSCP: a shell) — only if Mimir offers legacy SCP | Win + Linux | C |
| FileZilla | GPL | No scripting interface | — | — |

### 3.4 FISH and mc's shell link — not pursued

**Decided 2026-12-13: no FISH, no shell link.** FISH (1998, never standardised)
reaches files on a host that has nothing but a shell. Midnight Commander
dropped the native protocol in 4.8.31 (January 2024, ticket #4232) and keeps
only its shell link `sh://`, which sends full shell scripts. KIO's `fish://`
and lftp's `fish://` still exist. In practice SFTP has replaced all of them,
and every one of these clients also speaks SFTP: mc (`sftp://`), KIO
(`sftp://`) and lftp (`sftp://`). Mimir is no shell host. Supporting the shell
link would mean recognising mc's 15 helper scripts per mc version, for no
gain over SFTP. Mimir's SSH server therefore offers the `sftp` subsystem, a
`shell` only to the `admins` group (MimirCLI's command line, not a Unix shell),
and refuses `exec`; L5 checks that it does.

### 3.5 File-system semantics through a mount

Run on top of davfs2, sshfs and `rclone mount`, compared against the same
runs on the reference servers (only *differences* from the baseline count).

| Tool | License | What | Prio |
|---|---|---|---|
| [pjdfstest](https://github.com/pjd/pjdfstest) | BSD | POSIX syscall semantics: `rename`, `unlink`, `mkdir`, `open` flags, error codes | B |
| fsx (from xfstests) | GPL | Random read/write/truncate/mmap with verification — data integrity | B |
| fsstress | GPL | Concurrent operations | C |
| Real workloads: `git clone`, `tar x`, `unzip`, `rsync -a`, `sqlite3` on the mount | various | What users actually do | B |

### 3.6 Security, TLS and the browser frontend

| Tool | License | What | Prio |
|---|---|---|---|
| [testssl.sh](https://github.com/testssl/testssl.sh) | GPL-2 | TLS configuration of MimirCLI's HTTPS listener | **A** (M0) |
| OWASP ZAP baseline scan | Apache-2 | Passive scan of frontend and API: headers, cookies, CSP | B (M0) |
| Playwright (Chromium, Firefox, WebKit) | Apache-2 | End-to-end flows of the file browser against a real MimirCLI | B (M0) |
| [dotdotpwn](https://github.com/wireghoul/dotdotpwn) | GPL-3 | Path-traversal payloads via HTTP (API, WebDAV) — `VirtualPath` from outside | B |
| Mozilla HTTP Observatory (local) | MPL | Security headers | C |

### 3.7 Reference servers (for differential testing and harness self-tests)

| Server | Protocols | Why |
|---|---|---|
| Apache httpd + `mod_dav` | WebDAV | Passes litmus fully — the baseline for litmus |
| Go `golang.org/x/net/webdav` (`litmus_test_server.go`) | WebDAV | Small, strict, memory-only |
| WsgiDAV, SabreDAV | WebDAV | Python / PHP implementations |
| `rclone serve webdav` / `rclone serve sftp` | WebDAV, SFTP | Same code base as the rclone client — useful asymmetry check |
| **SFTPGo** | SFTP, WebDAV (+FTP) | The closest analogue to Mimir: virtual folders, per-user permissions, several protocols on one VFS |
| OpenSSH `sftp-server` | SFTP | The reference |
| Nextcloud / oCIS | WebDAV + OC dialect | Only if §7 decides for ownCloud compatibility |

## 4. Concept

### 4.1 Principles (inherited from the sibling suites)

- Every test names its source: `RFC 4918 §9.9.4`, `draft-ietf-secsh-filexfer-02 §6.5`,
  `Mimir README: "a move between two mounts is refused"`, or `interop: <peer> <version>`.
- A missing prerequisite is `Assert.Ignore("davfs2 not installed in WSL — run interop/setup-wsl.sh")`,
  never a red test.
- Peer versions are recorded in every result; pinned where the peer is built from source.
- Findings go into `FINDINGS.md` with stable IDs and are fixed upstream (Mimir, Hermod) with a test here.
- The code under test is exactly the pinned revision: `libs/MimirCLI` is pinned, and through it
  `libs/Mimir`, `libs/Hermod` and `libs/Styx` inside it. Unlike the XMPP suite,
  `git submodule update --init --recursive` is correct *here*, because there is only one chain of
  submodules and no second copy of a library beside it.

### 4.2 Targets: what a test runs against

```csharp
interface IMimirTarget : IAsyncDisposable
{
    string           Name           { get; }       // "mimir-inproc", "mimir-cli", "apache-moddav", "sftpgo" …
    TargetFeatures   Features       { get; }       // HttpApi | WebDav1 | WebDav2 | Sftp | Quota | …
    Uri?             HttpBase       { get; }       // https://host:port/
    Uri?             WebDavBase     { get; }       // https://host:port/dav/  (or wherever Mimir puts it)
    (string Host, int Port)? Ssh    { get; }
    Task SeedAsync(Scenario s, CancellationToken ct);   // identical world on every target
}
```

| Target | How it starts | Used for |
|---|---|---|
| `mimir-inproc` | `MimirServer` from the submodule, in the test process, `LocalStorage` in a temp dir, random ports | Fast default for every test |
| `mimir-cli` | The built `MimirCLI` executable as a child process with a prepared `config/` and `data/` | Smoke and end-to-end: switches, banner, real TLS cert, shutdown |
| reference servers | Docker containers (CI, Linux) or local installs | Differential baseline, harness self-test |

A test declares the features it needs; targets without them are skipped.
Which targets run is chosen by `MIMIR_TARGETS=mimir-inproc,apache-moddav` (default: Mimir only).

### 4.3 The scenario: one seeded world

Every target gets the same world, so results are comparable across targets and protocols:

```
logins   alice (groups: family), bob, carol (no grants), admin (admins)
mounts   /shared            → *        rw
         /teams/sales       → alice rw, @family r
         /readonly          → *        r
         /unavailable       → *        rw   (directory deliberately missing → 503 / Unavailable)
files    empty.txt (0 B), small.txt, big.bin (> 4 GiB, sparse, for 64-bit offsets and ranges),
         names: "a b", "100%", "#hash", "?q", "ä" in NFC and NFD, emoji, CJK,
         255-byte UTF-8 name, "Case" vs "case", leading dot, trailing space
```

Reference servers get the nearest equivalent (users, folders, permissions);
where a reference cannot express a rule (e.g. invisible mounts), the test is
Mimir-only and says why.

### 4.4 Test layers

**L1 — Protocol conformance (server suites and own RFC probes)**
litmus (all five suites), rclone `fstests`, `rclone test info`, REDbot, and own
C# probes in `conformance/` for what those miss: `Depth: infinity` handling
(RFC 4918 §9.1, may answer 403 `propfind-finite-depth`), `DELETE` on a
collection (RFC 4918 §9.6.1: acts with infinite depth — differs from the HTTP
API, which needs `?recursive`), `COPY`/`MOVE` with `Overwrite`, `If:` headers,
`Destination` with another host, lock refresh/timeout, quota properties
(RFC 4331), `PROPPATCH` atomicity, SFTP status codes per error, `realpath` of
`/`, `..` and made-up directories, `SSH_FXP_SYMLINK` refused.

**L2 — Client interop: one script, every client**
Each client runs the same scenario script, adapted to its command language:

1. sign in (right / wrong password / login without grants)
2. list `/` — only `home`, `shared`, `teams`, `readonly`, `unavailable`; never another login's home
3. `mkdir`, upload small and big, download and compare SHA-256, resume / range
4. rename within a mount; rename across mounts → refused, nothing copied
5. write into `/readonly` and into made-up `/teams` → refused with the protocol's "permission denied"
6. delete file, empty dir, non-empty dir (protocol-specific expectation)
7. mtime preservation (`scp -p`, rclone, `X-OC-Mtime`, `Win32LastModifiedTime`)
8. special names from §4.3 round-trip unchanged (bytes and normalisation)
9. locking where the client supports it (cadaver, davfs2, Windows, LibreOffice)
10. `/unavailable` answers "unavailable", does not hang

Results become one matrix: client × step → pass / fail / n.a.

**L3 — Cross-protocol consistency (Mimir's unique selling point)**
- Write via X, read via Y, for every pair of {HTTP API, WebDAV, SFTP}: same bytes, size, mtime, and an `ETag` that changes exactly when the content changes.
- A grant revoked at the prompt takes effect at once in an *open* SFTP session and an *open* davfs2 mount (README: "a grant taken away counts at once").
- A login removed / password changed: open sessions of every protocol end, not only browser sessions.
- `LoginThrottle` is shared across protocols — five wrong WebDAV passwords then an SFTP attempt.
- A WebDAV `LOCK` vs. an SFTP write to the same file: whatever the policy is (§7), it is the same everywhere.

**L4 — File-system semantics through mounts**
pjdfstest, fsx and the real workloads (§3.5) on davfs2, sshfs and `rclone mount`,
each against Mimir and against a reference server; a checked-in
`expected/<mount>-<reference>.txt` lists what fails on the reference too.

**L5 — Robustness and security**
Path encodings (`%2e%2e`, `%2f`, `\`, overlong UTF-8, NUL, `CON`, trailing dots —
all of `VirtualPath`'s refusals, from every protocol), dotdotpwn, XML attacks in
`PROPFIND`/`PROPPATCH`/`LOCK` bodies (billion laughs, external entities), huge
`Depth: infinity` trees, many concurrent connections, davtest, testssl.sh, ZAP.
On SSH, a login gets the `sftp` subsystem and nothing else; a login of the group `admins` also gets
MimirCLI's command line as its `shell` (Mimir phase 5, keys only). Never a real shell, and never an
`exec` that runs a command - including mc's `echo SHELL:; /bin/sh` and legacy `scp -t`/`-f` -, no
`pty-req` for anybody else, no port forwarding.

**L6 — Sync (later)**
Depends on Mimir's sync design: RFC 6578 `sync-collection`, or the ownCloud
dialect with `nextcloudcmd` and smashbox.

### 4.5 One error, three answers

The VFS has a small set of outcomes; each front-end must map them the same way.
This table is a *proposal* to be settled with Mimir's WebDAV/SFTP phases, and
then enforced by tests:

| VFS outcome | HTTP API | WebDAV | SFTP v3 |
|---|---|---|---|
| `NotFound` (incl. invisible mount) | 404 | 404 | `NO_SUCH_FILE` (2) |
| `AccessDenied` | 403 | 403 | `PERMISSION_DENIED` (3) |
| exists already | 409 | `MKCOL` 405, `COPY`/`MOVE` with `Overwrite: F` 412 | `FAILURE` (4) |
| parent missing | 409 | 409 | `FAILURE` (4) — Mimir phase 8 (proposed was `NO_SUCH_FILE`) |
| not empty | 409 | n/a (DELETE is recursive) | `FAILURE` (4) |
| `CrossMount` | 409 | 502 (RFC 4918 §9.9.4) — Mimir phase 7 | `FAILURE` (4) — Mimir phase 8 (proposed was `OP_UNSUPPORTED`) |
| `Unavailable` | 503 | 503 | `FAILURE` (4) or `NO_CONNECTION` (6) — to decide |
| invalid path | 400 | 400 | `FAILURE` (4) |

### 4.6 Peer platforms

Reuse the SSH suite's `PeerPlatform` / `WslInterop` (copied at first, with a
note of the source revision; extracted into a shared library only once a
third suite needs it):

- **Windows native:** OpenSSH for Windows, PuTTY, WinSCP, rclone.exe, curl.exe, the WebClient service, Python/Go/Node peers, Playwright.
- **WSL / Linux:** litmus, cadaver, davfs2, gio, kioclient, sshfs, lftp, pjdfstest, fsx, testssl.sh, REDbot.
- **Docker:** reference servers; FUSE mounts in CI (`--device /dev/fuse --cap-add SYS_ADMIN`).

Provisioning scripts as in the SSH suite: `interop/setup-wsl.sh`, `interop/setup-windows.ps1`.

### 4.7 Externals cloned from source

Everything built from source is cloned into **`~/libs/<name>`**, pinned to a
commit in `externals.json`, by `tools/clone-externals.sh` (Linux/WSL) and
`tools/clone-externals.ps1` (Windows). Note that `~` differs: in WSL it is
`/home/<user>/libs`, on Windows `%USERPROFILE%\libs`; Linux tools are cloned
on the Linux side, Windows tools on the Windows side.

| Name | Repository | Built for |
|---|---|---|
| litmus | github.com/notroj/litmus | L1 WebDAV |
| rclone | github.com/rclone/rclone | L1 `fstests` (needs the source; the binary alone has no tests) |
| pjdfstest | github.com/pjd/pjdfstest | L4 |
| xfstests (fsx only) | git.kernel.org/pub/scm/fs/xfs/xfstests-dev.git | L4 |
| redbot | github.com/mnot/redbot | L1 HTTP |
| testssl.sh | github.com/testssl/testssl.sh | L5 |
| dotdotpwn | github.com/wireghoul/dotdotpwn | L5 |
| smashbox | github.com/owncloud/smashbox | L6 (optional) |
| mc | github.com/MidnightCommander/mc | §4.11: builds of the oldest and newest supported tag with sftpfs, for the nightly; the distribution's mc for everyday runs. **Cloned 2026-12-13** (Windows `%USERPROFILE%\libs\mc`, `1cc1022e8`) |

Packaged peers (cadaver, davfs2, lftp, sshfs, gvfs, kio-extras, putty-tools)
come from Debian; versions are recorded, not cloned.

### 4.8 Reporting

- TRX per run; an `InteropReport` (as in the SSH suite) turns them into the L2 matrix
  and a target × suite table for L1 (litmus and rclone sub-tests individually).
- `FINDINGS.md` with prefixes: **A-** HTTP API, **W-** WebDAV, **S-** SFTP/SCP,
  **X-** cross-protocol, **V-** VFS rules, **T-** TLS/security, **M-** mounts.
- The README carries the current state line, as in the sibling suites.

### 4.9 CI

- `ci.yml` on every push: build, `conformance/` probes against `mimir-inproc`, Windows-native peers on `windows-latest`, Debian-container peers on `ubuntu-latest`.
- `nightly.yml`: everything, including Docker reference servers, FUSE mounts, litmus/rclone against every target, the version spread of OpenSSH/rclone where useful.

### 4.10 Repository layout (proposal)

```
MimirConformanceTests/
├── PLAN.md  README.md  FINDINGS.md  externals.json
├── MimirConformanceTests.slnx
├── build/CommonTestSettings.props
├── libs/MimirCLI/                  submodule (with Mimir, Hermod, Styx inside)
├── src/MimirConformance.Core/      targets, scenario seeding, peer platforms, result parsing
├── conformance/                    own probes from the specs, no foreign software
│   ├── MimirConformance.HttpApi.Tests/
│   ├── MimirConformance.WebDav.Tests/
│   ├── MimirConformance.Sftp.Tests/
│   └── MimirConformance.CrossProtocol.Tests/
├── interop/
│   ├── MimirInterop.WebDav.Tests/     litmus, cadaver, davfs2, gio, kio, rclone, WinSCP, WebClient …
│   ├── MimirInterop.Sftp.Tests/       sftp, scp, sshfs, rclone, lftp, psftp, WinSCP, mc (tmux) …
│   ├── MimirInterop.Mounts.Tests/     pjdfstest, fsx, workloads
│   ├── MimirInterop.Http.Tests/       REDbot
│   ├── MimirInterop.Security.Tests/   testssl.sh, ZAP, dotdotpwn, davtest
│   ├── MimirInterop.Browser.Tests/    Playwright
│   ├── reference-servers/             docker-compose: apache-moddav, xnet-webdav, wsgidav, sftpgo, rclone-serve
│   ├── setup-wsl.sh  setup-windows.ps1
├── tools/clone-externals.sh  tools/clone-externals.ps1
└── InteropReport/
```

### 4.11 Midnight Commander over `sftp://`

**Decided (2026-12-13): mc is a first-class client, over SFTP only** (§3.4).
mc has its own SFTP client built in, *sftpfs* on libssh2 (`sftp://login@host:port/path`,
or "SFTP link" in the menu). It is a different implementation from OpenSSH's
`sftp`, and it runs no scripts. What it needs is read from `~/libs/mc`
(`src/vfs/sftpfs/`, `1cc1022e8`):

- **Authentication:** password and keyboard-interactive (asked in mc's own dialog),
  a public key from a file, or the ssh agent. The host key is checked against
  `~/.ssh/known_hosts` and written there. Parts of `~/.ssh/config` are read
  (`config_parser.c`).
- **SFTP requests:** plain version 3, no OpenSSH extensions: `OPEN`/`READ`/`WRITE` with
  seek (so a copy can resume), `STAT`/`LSTAT`/`FSTAT`, `SETSTAT` with permissions,
  times and uid/gid (after a copy, to keep the attributes), `OPENDIR`/`READDIR`,
  `MKDIR`, `RMDIR`, `REMOVE`, `RENAME`, `READLINK`, `SYMLINK`.
- **libssh2 underneath:** that library's set of algorithms is narrower than OpenSSH's.
  The transport is covered by `SSHConformanceTests` (curl on libssh2). Here it only
  matters that the distribution's libssh2 can reach a default MimirCLI.

**Consequences for Mimir:**
- `SETSTAT` after every copy must not end in an error dialog in mc (decision 8 in §7).
  It did for every file that is not 0644, until `05f6c88` (FINDINGS S-1).
- `RENAME` onto an existing name, or into another mount, is refused. mc shows the
  error, then copies and removes the source, so Mimir must refuse cleanly and leave
  both files intact. It does.
- `SYMLINK` gets `OP_UNSUPPORTED`. `READLINK` on a VFS entry gets `NO_SUCH_FILE`
  or `FAILURE`, because nothing in the VFS is a link.
- Made-up directories and read-only mounts show modes without write bits, so mc greys
  out the write actions before it tries them.

**How it is tested — part of `interop/MimirInterop.Sftp.Tests`:** mc in tmux (`send-keys`,
`capture-pane`), in WSL and on the Debian CI leg:
- connect to `sftp://alice@host:port/` with a key; the login's password does not let in (Mimir takes
  no passwords over SSH, §7 decision 9). Not with a one-time password: mc answers no prompt but
  "Password: " (FINDINGS, "Checked and in order");
- the root shows only what alice may see;
- F5 copy in both directions (small file, special names from §4.3; beyond 4 GiB as a copy from the
  server that goes on there, which sends 1 MiB instead of 4 GiB);
- F6 rename within a mount, and across mounts (refused, and mc copies and removes);
- F7 mkdir, F8 delete (file, directory tree);
- F3 view, F4 edit; go on with a copy ("Reget");
- write into `/readonly` and `/teams` (refused, with mc's error dialog and not a hang);
- a grant revoked while mc is connected (L3).

This runs against the distribution's mc (`MidnightCommanderTests`, since 2026-12-30). In the nightly it
is also to run - not done yet - against mc built from
`~/libs/mc` at the oldest and newest supported tags, with sftpfs enabled.

## 5. Milestones

| | When | Content |
|---|---|---|
| **M0** | now | Skeleton, `IMimirTarget` with `mimir-inproc` and `mimir-cli`, scenario seeding, `PeerPlatform`. HTTP API: own probes for RFC 9110 ranges/conditionals and the error table, REDbot, testssl.sh, ZAP baseline, Playwright smoke. Reference servers in Docker; litmus and rclone `fstests` green against Apache/SFTPGo — the harness proves itself before Mimir speaks WebDAV |
| **M1** | Mimir WebDAV phase | litmus against Mimir, own WebDAV probes, L2 with curl, cadaver, rclone, gio, davfs2, WinSCP, Windows WebClient; L3 API ↔ WebDAV |
| **M2** | Mimir SFTP phase | L2 with sftp, scp, rclone, sshfs, lftp, psftp, WinSCP **and mc `sftp://` through tmux**; rclone `fstests` over SFTP; L3 for all pairs; revocation in open sessions |
| **M3** | after M2 | L4 mounts (pjdfstest, fsx, workloads), L5 hardening, B-priority clients |
| **M4** | Mimir sync phase | L6 according to the sync design |

### M0 progress (2026-12-13)

Done:
- the skeleton (`MimirConformanceTests.slnx`, `build/`, `src/MimirConformance.Core`);
- the targets `mimir-inproc`, `mimir-inproc-tls` and `mimir-cli` (MimirCLI as a child process,
  `config/` prepared, ports and host key read from the banner) - the HTTP API tests run against all three;
- the command line over SSH, with the OpenSSH client: admin with a key gets it, nobody else; exec
  (incl. mc's shell link and legacy scp), forwarding, passwords and unknown keys refused; the banner's
  host key is the one presented;
- how `mimir-cli` starts MimirCLI: `config/users.json` written beforehand with the library (MimirCLI
  takes no environment variables by design), `mounts.json` by hand in the format of
  `MimirCLI/config/README.md`, keys in `config/ssh/authorized/<login>`, the certificate with
  `--certificate`; `--port 0 --ssh-port 0`; ready at the line after the banner ("Press Ctrl+C to
  stop"), ports and host key read from the banner; stopped with SIGTERM on Linux;
- the scenario of §4.3, without the file over 4 GiB;
- the administration interface;
- raw HTTP;
- the Linux peer runner (WSL `--exec`, or `/bin/sh`);
- 276 conformance tests of the HTTP API; findings A-1 to A-4 (FINDINGS.md) fixed in MimirCLI `c9ac9072`;
- `externals.json` and `tools/` (litmus cloned into `~/libs/litmus` and built);
- the Apache `mod_dav` reference in Docker, with litmus 106/106 and its baseline on record;
- the CI and nightly workflows.

- administration of `mimir-cli` at its command line over SSH (`mount grant`, `user passwd`,
  `user remove`): the revocation tests of the HTTP API run against the program too; their SSH siblings:
  a removed key, a login taken out of @admins and a removed login end open sessions at once, a new
  password leaves a key session running, `who` lists SSH sessions with their keys, `sessions end`
  signs a browser out;

- REDbot (`interop/MimirInterop.Http.Tests`, 2026-12-19): the frontend, the JSON API,
  downloads over the API and WebDAV, a listing, a 401 and a 404 on every target, through
  `tools/redbot-json.py` (REDbot's command line sends no login) - nothing bad; its two
  warnings are httplint's (FINDINGS.md, "Checked and in order");
- testssl.sh (`interop/MimirInterop.Security.Tests`, 2026-12-19): one scan per TLS target,
  the tests reading its JSON by finding id - A+, with T-1 (SHA-1 in the TLS 1.2
  ServerKeyExchange, confirmed with `openssl s_client`) and T-2 (CBC without
  encrypt-then-MAC), both Schannel's defaults on Windows and neither seen on Linux
  (nightly of 2026-12-21).

Still open in M0:
- ZAP baseline, Playwright;
- more reference servers (Go `x/net/webdav`, WsgiDAV, SFTPGo).

### M1 progress (2026-12-14)

Mimir phase 7 (WebDAV below `/dav`, class 1 and 2; 423 `Locked` in the API) is pinned with
MimirCLI `818028c` (Mimir `eb6741d`).

Done:
- litmus against `/dav` on `mimir-inproc`, `mimir-inproc-tls` and `mimir-cli`, in alice's private
  directory with HTTP Basic: `basic`, `copymove`, `locks` and `http` pass; `props` passes but for dead
  properties, which the README declines (PROPPATCH 403) - every line that is not "pass" is on record
  with its reason in `interop/reference-servers/expected/litmus-mimir.txt`, so a new one fails the test;
  no findings;
- a target can listen on the one address Linux reaches this machine at (`LinuxPeer.AddressForLinuxAsync`,
  proven by a probe listener), with that address in its certificate - Hermod answers a Host its
  certificate does not cover with 421;
- `LockTests` (HTTP API, all three targets): a lock taken over WebDAV makes the API answer 423 `Locked`,
  naming the path, for everybody, the holder included - an upload over the file, removing or moving it,
  moving something onto it, removing or moving a folder above it; Depth 0 on a folder keeps what is in
  it but lets a file in it change, Depth infinity locks everything below; reading is not locked; UNLOCK
  and a lock's time running out free it again; a token counts only for the login that took the lock.

- `MimirConformance.WebDav.Tests` (all three targets, 309 runs), own probes from RFC 4918 and the
  README: the If header - lists as alternatives, conditions of a list all holding, entity tags,
  `Not`, `DAV:no-lock`, tagged lists by URL and by path, every resource named having to hold,
  another server's tag, a folder's token given along, what is no If header (400); COPY and MOVE -
  a move across mounts 502 and nothing moved (file, folder, over a file with `Overwrite: T`), COPY
  across mounts and keeping the time of change, 201/204/412/403, a Destination on another server
  or outside `/dav` 502; PROPFIND - Depth infinity and none refused with `propfind-finite-depth`,
  Depth 0/1, hrefs percent-encoded, mounts a login may not read not listed, allprop, propname,
  404 propstats; the time of change - `Win32LastModifiedTime` on files and folders, Windows' other
  `Win32…` taken and forgotten, all or none (424), 409 for no date, `getlastmodified` protected,
  `/readonly` 403; `X-OC-Mtime` new and over, with a fraction, and left aside where it is no time;
  locks - lockdiscovery with the token for its holder alone, the LOCK answer, a deep lock's root,
  timeouts (asked for, 10 min default, 1 h at most), refresh without a body, 412 without a token,
  no refresh or UNLOCK by another login, 423 with `no-conflicting-lock`, shared locks, LOCK where
  nothing is, a lock not going along with a move or removal; status codes - OPTIONS without
  signing in, 401 with a Basic challenge, the WebDAV column of §4.5;
- `MimirConformance.CrossProtocol.Tests` (L3, API ↔ WebDAV, all three targets, 99 runs): the same
  bytes, size, ETag and time of change both ways; the ETag changing with a write from either side
  and staying for reads and locks; `If-Match` across protocols; `X-OC-Mtime`,
  `Win32LastModifiedTime` and COPY as the API sees them; folders made, files removed and moved on
  either side; names beyond ASCII both ways; the rows of §4.5 over both; a grant taken away, given
  or turned down, a new password and a removed login counting at once over WebDAV; one throttle of
  wrong passwords for both;
- `TargetTestBase` moved into `MimirConformance.Core` for all conformance projects;
- finding [X-1](FINDINGS.md#x-1): a name with `%` and two hex digits cannot be reached over HTTP; fixed since.

- L2 with cadaver (`86572cc`, 0.28 with its bundled neon 0.36) and rclone (v1.76.1), both built in
  `~/libs` (`tools/build-cadaver.sh`, `tools/build-rclone.sh`), on all three targets, over TLS
  trusting the target's certificate alone (cadaver: `SSL_CERT_FILE`; rclone: `--ca-cert`) - and a
  test each that without it they refuse; a target exposes its certificate as `CertificatePem`.
  The steps of §4.4: sign in with the right and a wrong password, the listing of alice and carol,
  upload and download of a small and a 20 MiB file with the same SHA-256 in Linux and over the API,
  a tree synced and its changes synced again (rclone), move within a mount, move into another
  mount (cadaver: 502, nothing moved; rclone: finding [W-1](FINDINGS.md#w-1)), copy into another,
  `/readonly` 403, delete of a file, an empty and a full folder, names beyond ASCII and with
  spaces, the time of change (rclone with `owncloud` and `rclone`: `X-OC-Mtime` kept, a changed
  time alone synced by uploading again; with `other`: none, checked by size), locks (cadaver locks,
  writes with its token, and its lock holds against the API and alice's cadaver; unlock frees;
  rclone meets bob's lock with 423), `/unavailable` 503 at once;
- the interop tests run with `-c Release`, the build the firewall rule of the README opens.
- finding [W-2](FINDINGS.md#w-2), seen in cadaver's listing: the root, `/teams` and a missing
  mount claim 1 January 1970 as their time of change, over WebDAV and the API.

- L2 with gio (GVfs 1.57, what GNOME's and Xfce's file managers use) and davfs2 1.7.1, Debian's
  packages in a container (`interop/clients`): gio on a D-Bus session, davfs2 mounted through FUSE and
  driven with `cp`, `mv`, `rm`, `ls`, `touch`. The same steps as for cadaver and rclone; what differs:
  neither can set a time of change (gio refuses `time::modified`, `touch` on davfs2 stays in its
  cache), GIO refuses to remove a full folder itself (as against Apache), and davfs2 locks what it has
  open for writing - the API meets that lock with 423 until the file is closed and uploaded. A move
  into another mount fails in gio and davfs2 as in rclone: W-1 now covers all three. davfs2 1.7.1
  needs `buf_size 64` on Linux 6.16 and later, or it reads no directory.

- L2 with WinSCP 6.5.7 on Windows, in its scripting mode (`WinSCP.com /ini=nul /script=`), on all
  three targets, over TLS with the target's certificate pinned by its SHA-256 fingerprint. The same
  steps, `synchronize remote` for the tree. A move into another mount fails as in the other clients
  (W-1); `put -preservetime` loses the time of change, because WinSCP sets it with a `PROPPATCH` of
  `DAV:getlastmodified`, which Mimir refuses - finding [W-3](FINDINGS.md#w-3). WinSCP 6.5.7's own
  `rmdir` crashes over WebDAV before it sends a request; `rm` removes folders.

- L2 with Windows' WebClient (the network drive of the Explorer) on both TLS targets: `net use` to
  `\\localhost@SSL@port\dav`, then the file functions of Windows on it (`File.Copy`, `File.Move`,
  `Directory.Delete`, `File.SetLastWriteTimeUtc`, a `FileStream` without sharing for the lock). WebClient
  sends HTTP Basic only over HTTPS (`BasicAuthLevel` 1) and only to a certificate Windows trusts, so
  the TLS targets can take a fixed certificate for `localhost` (`MimirTargets.Start(..., Certificate)`),
  which `tools/trust-webclient-certificate.ps1` makes and trusts once per Windows user; without it the
  tests are skipped, and in CI (Windows Server has no WebClient without a restart). Locks (a file
  open without sharing is `LOCK`ed, the API meets 423), `Win32LastModifiedTime`, names and the
  20 MiB copy work; a move into another mount fails as in the others (W-1, `ERROR_GEN_FAILURE`), and
  for the minute after the WebClient listed `/dav/`, `/unavailable` lists as an empty folder -
  finding [W-4](FINDINGS.md#w-4). The redirector counts the terminating NUL into every name it
  reports, so .NET (Core) sees `home\0` and `.\0` - against rclone's server too; the tests strip it.

### Mimir phase 5, as announced (2026-12-13)

What the SSH targets of M2 build on:
- one SSH port for the admin command line (`shell`, group `admins`) and, from phase 8, `sftp`;
- the library API `MimirSshServer.Start(new MimirSshServerOptions { FileSystem, Keys = new SshKeys(dir),
  HostKey, ListenAddress, Port = 0, ShellHandler, ShellGroup = "admins" })`, with `Port`, `HostPublicKey`,
  `HostKey` ("ssh-ed25519 SHA256:…"), `KnownHostsLine(host)`, `Sessions` and `End(login|id, because)` -
  the in-process SSH target uses it like `MimirServer.Start`;
- MimirCLI switches `--ssh-port`, `--ssh-listen` (default localhost), `--no-ssh`,
  `--authorize-ssh-key login=file.pub`, `--systemd-unit`;
- MimirCLI keeps the host key in `config/ssh/ssh_host_ed25519_key` and prints fingerprint and port in
  its banner;
- a removed login, one taken out of `admins`, or a removed key loses its open SSH sessions at once
  (`Accounts.Changed` / `SshKeys.Changed`); a new password deliberately leaves a key-authenticated session
  running. `sessions list/end` and `who` cover SSH - the revocation tests of the HTTP API get SSH siblings;
- `MimirServer.Start`/`MimirServerOptions`, `VirtualFileSystem`, `MountTable.Grant`,
  `Accounts.SetPassword`/`Remove` stay stable.

### Pin raised to MimirCLI `da4ebc7` (2026-12-21)

From `818028c` (phase 7) to `da4ebc7` (Mimir `5388452`): phase 8 SFTP, phases 9-13 sync, replication
and the sync client, sync over SSH, one brake on guessing for HTTP and SSH, 100 connections per
address, passwords of twelve characters at least, `--web-port`/`--web-listen`. M2 (SFTP) and M4 (sync)
no longer wait for Mimir.

What the suite had to follow: `mimir-cli` starts with `--web-port 0 --web-listen ...` (`--port` and
`--listen` are gone) and reads the web port from the banner's second line where it listens on the
loopback only; the SSH test of the offered methods now wants `publickey` and the one-time password
methods and never `password`; MimirCLI started with its input a pipe reads commands from it and says
so. Everything else ran unchanged: HTTP API 453/453, WebDAV 309 + W-2, cross-protocol 99 + X-1,
program 24 + 1 skipped, the interop suites with the same results as at `818028c` - every open finding
is still open.

Still to test from it (M2): that the login's password typed at `keyboard-interactive` is refused
(OpenSSH with `SSH_ASKPASS`), one-time passwords over SSH and HTTP (`Authorization: TOTP`), the brake
on guessing over SSH, the connection limit.

### Pin raised to MimirCLI `cad8bee` (2026-12-28)

From `da4ebc7`: Hermod's fixes (SSH, WebSockets, certificates checked against UTC, macOS) and Mimir's
newer frontend packages; nothing of Mimir's own behaviour. Building the frontend now takes
Node.js 22.15. The suite had nothing to follow, and every open finding is still open: HTTP API
453/453, WebDAV 309 + W-2, cross-protocol 99 + X-1, program 24 on Windows and 25 on Debian + C-1 and
C-2, litmus, cadaver, rclone, gio, davfs2, WinSCP and the WebClient as before (W-1, W-3, W-4).
REDbot, testssl.sh and the `mod_dav` reference have not run at this revision yet.

New is C-2: SIGTERM does not stop MimirCLI while its input is an open, silent pipe. The gate's
SIGTERM test had kept that pipe open, so the CI on Debian and the nightlies were red from 2026-12-22
on. `mimir-cli` can now start with its input at its end (`InputEnds`), as under systemd, and ends its
input before it is stopped at the end of a fixture.

### Pin raised to MimirCLI `1aa24f4` (2026-12-29)

From `cad8bee`, with Mimir `28630f7`: SIGTERM stops the program cleanly (C-1 and C-2 fixed, both tests in
the gate); a trash and old versions, passkeys, letter boxes, the administration in the browser; the
configuration and the private directories closed to other users of the machine. TOTP.NET is a submodule of
its own, and building the frontend takes Node.js 22.18.

The suite had nothing to follow. `mimir-cli` keeps what is removed or replaced for 30 days, as the
program does by default, and `mimir-inproc` keeps nothing, as Mimir does by default: the same tests run
with a trash and without.

Green at this revision: HTTP API 453, WebDAV 309, cross-protocol 99, SFTP 82 on Windows and 86 on Debian,
program 24 and 27, REDbot 195, testssl.sh 46 (in Linux), and 273 with litmus, the `mod_dav` reference,
cadaver, rclone, gio, davfs2, WinSCP and the WebClient. Every other finding is still open, measured again:
X-1, W-1 to W-4, S-1, S-2, and T-1 and T-2 on Windows (with OpenSSL's client). `ssh.exe` hung once more on
a busy machine (FINDINGS, "Not yet explained").

Still to test from it: the trash and the old versions over every protocol (who sees them, the quota, what
WebDAV and SFTP leave there), letter boxes (that nothing is told, replaced or had back), the
administration (who may, the password asked once more), passkeys.

### Pin raised to MimirCLI `05f6c88` (2026-12-31)

From `1aa24f4`, with Mimir `0c95d4a` and Hermod `f2a4b4a0`: S-1 and S-2 are fixed, their tests in the
gate; the replication forgets old removals (`--keep-removals`) and finds changes faster; what an SSH
client sent is logged without control characters. Mimir's README now promises that another mode is passed
over where the login may write; the test of `chmod` follows it, and one for `/readonly` is new.

Green at this revision: HTTP API 453, WebDAV 309, cross-protocol 99, SFTP with OpenSSH 94 on Windows and
106 on Debian, Midnight Commander 46 from both, program 24 and 27; in Debian also REDbot 195,
testssl.sh 46, litmus 15, cadaver and rclone 88. WinSCP and the WebClient on Windows show W-1, W-3
and W-4 and nothing else. Not run, for want of Docker: gio, davfs2 and the `mod_dav` reference. Red are
the tests of X-1, W-1 to W-4, and of nothing else; T-1 and T-2 were measured with OpenSSL's client.
`ssh.exe` hung again, and could be brought to it outside the suite (FINDINGS, "Not yet explained").

### Pin raised to MimirCLI `9266bd6` (2027-01-01)

From `05f6c88`, with Mimir `2ff3398` and Hermod `64cf1f37`: X-1 is fixed, its tests in the gate. As Mimir
now takes what it refused as encoded twice, new tests hold it to decoding once: no way out of a mount, and
`copy%20of` and `copy of` are two files. Hermod also brings an audit of SFTP, which Mimir's README does not
mention, a longer queue of waiting clients on Windows, and ends to SSH connections whose peer takes nothing more.

Green at this revision: HTTP API 468, WebDAV 309, cross-protocol 108, program 27 on Debian and 23 of 24 on
Windows, SFTP 152 and 134 in the gate and 108 more with Midnight Commander, rclone and sshfs from each; in
Debian also REDbot 195, testssl.sh 46, and litmus, cadaver and rclone over WebDAV 103. Red are the tests of
W-1 to W-4, S-3 and S-4, and once `NotAnAdmin_GetsNoCommandLine` on Windows, where ssh hung, as it
does at `05f6c88`, too (FINDINGS, "Not yet explained"). T-1 and T-2 were measured with OpenSSL's client. Not run,
for want of Docker: gio, davfs2 and the `mod_dav` reference.

### Pin raised to MimirCLI `043d620` (2027-01-01)

From `9266bd6`, with Mimir `9dca378` and Hermod `ddb5d7f3`: S-3 is fixed. Its test with sshfs is no longer a
known issue, and a new one with OpenSSH's sftp, which sends the bytes of its batch as they are, brings it into
the gate on Windows and Linux. Hermod also keeps two SSH servers of one user off the same port outside of
Windows; that is not tested here. The rest of what it brings is for SMTP.

Green at this revision: HTTP API 468, WebDAV 309, cross-protocol 108, program 27 on Debian and 24 on
Windows, SFTP 158 and 140 in the gate and 110 more with Midnight Commander, rclone and sshfs from each; in
Debian also REDbot 195, testssl.sh 46, and litmus, cadaver and rclone over WebDAV 103. Red are the tests of
W-1 to W-4 and S-4, and nothing else. T-1 and T-2 were measured with OpenSSL's client. Not run, for want of
Docker: gio, davfs2 and the `mod_dav` reference.

### Pin raised to MimirCLI `64fe889` (2027-01-01)

From `043d620`, with Mimir `d095902`, Hermod `8d6ca431` and Styx `a879f9ae`: S-4 and F-1 are fixed,
their tests in the gate. `RawSftp` in Core speaks SFTP request by request over OpenSSH's connection, for
what no client does when asked to - two handles on one file, a rename before the CLOSE. Of what Hermod
brings, this matters here: a handle belongs to the session that opened it, an append goes to the end
whatever its offset, and what a login is confined to holds. That is tested in Hermod and
SSHConformanceTests, not here.

The suite itself: NUnit 5.1.0 and NUnit.Analyzers 4.17.0.

Green at this revision: HTTP API 468, WebDAV 309, cross-protocol 120, program 27 on Debian and 24 on
Windows, SFTP 174 and 156 in the gate and 114 more with Midnight Commander, rclone and sshfs from each; in
Debian also REDbot 195, testssl.sh 46, and litmus, cadaver and rclone over WebDAV 103. Red are the tests of
W-1 to W-4, and nothing else. T-1 and T-2 were measured with OpenSSL's client. Not run, for want of
Docker: gio, davfs2 and the `mod_dav` reference.

### M2 progress (2026-12-29)

Done:
- SSH in the target `mimir-inproc`, where a test asks for it (`WithSsh`), wired as MimirCLI does it; a
  key for every login of the scenario on both SFTP targets (`TargetSshKeys`);
- `interop/MimirInterop.Sftp.Tests` with this machine's own OpenSSH client, on Windows and Linux, so it
  is part of the gate: `OpenSshSftpTests` (all steps of §4.4 L2, resume, an upload broken off, modes,
  links, invalid names), `OpenSshScpTests` (scp over SFTP; `scp -O` refused), `OpenSessionTests` (a
  grant, the right to write, a login, a lock changed under an open session and an upload on its way);
- findings S-1 and S-2, both fixed since;
- Midnight Commander in tmux (§4.11, 2026-12-30): `MidnightCommanderTests`, with the driver
  `MidnightCommander` and `LinuxSftpClientFixture` for every SFTP client that runs in Linux. A target now
  serves SSH on the address Linux reaches, as it does HTTP. Missing: a file over 4 GiB sent in one
  go, a key from `~/.ssh/config` (mc looks for it in the real home, whatever HOME says), and mc built from
  source.

- rclone, psftp, WinSCP and sshfs (2027-01-01): `RcloneTests` and `RcloneFstests` (L1, the test
  program built by `tools/build-rclone.sh`), `PsftpTests` on Windows and Linux, `WinScpTests`,
  `SshfsTests` - with a thousand random reads and writes of one file, compared with a local one, and
  tar, rsync and git at work in the mount, a first piece of L4. `PuttyKey` in Core writes the keys as
  PuTTY wants them, `WinScp` runs WinSCP for WebDAV and SFTP alike. Findings S-3 and S-4, both fixed since. The
  nightly installs sshfs and putty-tools.
- Signing in and limits over SSH (2027-01-02): `OneTimePasswordTests`, `SshThrottleTests` and
  `SshConnectionLimitTests`, and psftp with a one-time password. Both SFTP targets have one-time password
  secrets now, as MimirCLI does; `SshAskPass` in Core answers OpenSSH's questions, `OneTimePassword` makes the answers.
  Each test comes from a loopback address of its own (127.0.1.x), as wrong secrets are counted per address. Findings
  S-5 to S-9. `ConnectionLimitTests` does the same for HTTP, 100 per address, and found nothing.
- SFTP ↔ WebDAV: `SftpAndWebDavTests`, 22 tests on both SFTP targets - content, ETag, times, names, rights, locks, an
  upload not yet closed, and the SFTP column of §4.5. Nothing found.

At this state (MimirCLI `64fe889`, 2027-01-02) green: HTTP API 471, WebDAV 309, cross-protocol 164, program 27 on Debian
and 24 on Windows, SFTP 199 on Windows and 181 on Debian in the gate, and the clients as on 2027-01-01. Red are the
tests of W-1 to W-4 and S-5 to S-9, and nothing else.

Next: lftp, which is not installed here yet; a file over 4 GiB in one go; mc built from source. (The status `/unavailable` gets on the wire is in `PsftpTests`, as psftp, unlike
sftp and scp, says what it was told.)

## 6. First concrete steps (M0)

1. `MimirConformanceTests.slnx`, `build/CommonTestSettings.props`, `src/MimirConformance.Core` with
   `IMimirTarget`, `MimirInProcessTarget`, `Scenario` — referencing `libs/MimirCLI/libs/Mimir/Mimir/Mimir.csproj`.
2. `conformance/MimirConformance.HttpApi.Tests`: the API table of the Mimir README, the error
   codes of §4.5, `Range`/`If-*` per RFC 9110 §13–14, the throttle.
3. `externals.json` + `tools/clone-externals.sh` (litmus, rclone, redbot, testssl.sh into `~/libs`).
4. `interop/reference-servers/docker-compose.yml` and a first litmus run against Apache `mod_dav`.
5. CI workflow.

## 7. Open decisions

1. ~~**WebDAV class 1 or class 2?**~~ — **decided by Mimir's WebDAV phase:** class 1 and 2, exclusive
   and shared write locks, Depth 0 and infinity, kept in memory (Mimir README, "Locks"). Tested by
   litmus `locks`, `LockDiscoveryTests`, the API's 423 tests and cadaver (L2).
2. **ownCloud/Nextcloud dialect?** (`status.php`, OCS capabilities, `remote.php/dav/files/<login>`,
   `X-OC-Mtime`, chunked uploads.) — **partly decided by Mimir's WebDAV phase:** WebDAV lives at
   `/dav`, with no `status.php`, OCS or `remote.php` paths, and of the dialect only `X-OC-Mtime` on
   `PUT` is understood (rclone's `owncloud` and `rclone` vendors use it, L2). Still open, for the sync
   phase (M4): whether `nextcloudcmd`, the Nextcloud/ownCloud apps and smashbox are to work with Mimir -
   that would take the rest of the dialect, and would shape the sync design.
3. ~~**Setting mtime over WebDAV**~~ — **decided by Mimir's WebDAV phase:** `X-OC-Mtime` on `PUT`
   (seconds since 1970, above 0 and below the year 10000) and `PROPPATCH` of Windows'
   `Win32LastModifiedTime`; Windows' other `Win32…` properties are taken and forgotten, everything else,
   `DAV:getlastmodified` included, is refused - all of it or none. Tested by `ModificationTimeTests`
   and rclone's `owncloud` vendor, which falls back to uploading again when its `PROPPATCH` is refused.
4. ~~**FISH and Midnight Commander**~~ — **decided 2026-12-13:** no FISH and no shell link. mc is a
   first-class client over `sftp://` (§3.4, §4.11).
5. ~~**Legacy SCP (`scp -O`)?**~~ — **decided 2026-12-13:** no. The user told the Mimir session that
   FISH and SCP are not needed. OpenSSH's `scp` speaks SFTP since 9.0 and works with Mimir's SFTP as it is.
6. ~~**Locks vs. other protocols**~~ — **decided by Mimir's WebDAV phase:** the virtual file system
   checks the locks, not WebDAV, so every protocol meets them: the JSON API answers `423 Locked`
   (tested in the HTTP API and L3), and SFTP will refuse a write to a locked file the same way - an L3
   test for M2.
7. ~~**Docs language**~~ — **decided:** English, like the sibling suites; README, PLAN and FINDINGS
   are written so.
8. **`chmod` / `chown` over SFTP:** the VFS has no Unix modes or owners, yet mc sends `SETSTAT` with
   permissions, times and uid/gid after every copy. Mimir can answer success and ignore them, which
   keeps mc and `scp -p` quiet, or refuse them, which is honest
   but noisy. Recommendation: `chmod` accepted and ignored when the login may write, `chown` refused.
   **Decided otherwise by Mimir's phase 8** (`963de90`): SETSTAT sets size and time of change; a mode
   other than the one shown (`0644`/`0444`, `0755`/`0555`) or any change of owner is refused
   (`OP_UNSUPPORTED`), and then nothing of the request is done - the time neither. mc, `scp -p` and `sftp put -p` did not get on with that
   (FINDINGS S-1). **Since `766b295` and `0c95d4a` as recommended here:** another mode is passed over
   without a word where the login may write, and is `Permission denied` where it may not; a change of
   owner is refused. WinSCP, psftp and sshfs get on with that (2027-01-01).
9. ~~**SSH public keys per login**~~ — **decided 2026-12-13 by the Mimir session:** OpenSSH
   `authorized_keys` per login under `config/ssh/authorized/<login>`, managed at the command line.
   Phase 5 accepted keys only. Since `3bc3811` a login signs in over SSH with a key or a time-based
   one-time password (`keyboard-interactive`, or Hermod's `totp@open.charging.cloud`) - never with its
   password. mc therefore connects with a key; a one-time password it cannot send (FINDINGS).
