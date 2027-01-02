# Mimir Conformance Tests

[![CI](https://github.com/Vanaheimr/MimirConformanceTests/actions/workflows/ci.yml/badge.svg)](https://github.com/Vanaheimr/MimirConformanceTests/actions/workflows/ci.yml)
[![Nightly](https://github.com/Vanaheimr/MimirConformanceTests/actions/workflows/nightly.yml/badge.svg)](https://github.com/Vanaheimr/MimirConformanceTests/actions/workflows/nightly.yml)

Conformance and interoperability tests for **Mimir**, the file server of
[MimirCLI](https://github.com/Vanaheimr/MimirCLI) — its HTTP API and its
WebDAV and SFTP front-ends over one virtual file system —
judged against the RFCs and against independent open-source clients, test
suites and reference servers, not against Mimir itself.

Same shape as the sibling suites (DNS, NTS, SSH, SMTP, HTTP/1…3, XMPP):
MimirCLI is a git submodule under `libs/` (carrying Mimir, Hermod, Styx,
MetrologicalCBOR.NET and TOTP.NET),
and the tests build against exactly the pinned revisions.

> **State (2027-01-02, MimirCLI `64fe889`, Mimir `d095902`):** milestone M0
> nearly done, M1 (WebDAV) well on its way, M2 (SFTP) nearly done. Three targets: Mimir in process over HTTP and over TLS, and the
> MimirCLI program itself as a child process (`mimir-cli`, started from a
> prepared configuration folder, administered over its SSH command line).
> 471 runs of the HTTP API tests - with what a WebDAV lock does to the API:
> 423 `Locked` for everybody, the holder included -, 309 of Mimir's WebDAV
> (the If header with all its lists and conditions, 502 for a move across
> mounts, `propfind-finite-depth`, `Win32LastModifiedTime` and `X-OC-Mtime`,
> lockdiscovery with the token for its holder alone, timeouts, refreshes, the
> status codes of PLAN §4.5), 164 of what the API, WebDAV and SFTP see of each other
> (bytes, size, time of change, ETag, names, the error table, a grant or
> password changed, one throttle of wrong passwords), and 27 tests of the
> program and its command line over SSH (keys or one-time passwords and never a
> password, @admins only, no exec, no
> forwarding; a removed key, login or admin membership ends open sessions at
> once) - all green; the four findings of the first run,
> [A-1 to A-4](FINDINGS.md), are fixed in Mimir, and so is
> [X-1](FINDINGS.md#x-1), a name with `%` and two hex digits, out of reach of
> HTTP until `9266bd6`. cadaver, rclone, gio (GVfs), davfs2, WinSCP and Windows' WebClient
> go through the steps of a session (L2) on every target (the WebClient on the
> two over TLS) - sign in, list, upload and download 20 MiB,
> sync a tree, move, copy, delete, names, time of change, locks, `/readonly`,
> `/unavailable` - and do what they should, but for [W-1](FINDINGS.md#w-1):
> rclone, gio, davfs2, WinSCP and the WebClient cannot move between mounts;
> [W-3](FINDINGS.md#w-3): WinSCP keeps no time of change;
> [W-4](FINDINGS.md#w-4): the WebClient shows an unavailable mount as an empty
> folder for a minute; and [W-2](FINDINGS.md#w-2), cosmetic: directories without a time of
> change of their own claim 1 January 1970. testssl.sh grades the HTTPS
> listener A+ (TLS 1.2 and 1.3 only, forward secrecy throughout, none of the
> known attacks), but for two leftovers of Schannel's defaults in TLS 1.2 on
> Windows: [T-1](FINDINGS.md#t-1), a ServerKeyExchange signed with SHA-1 on
> request, and [T-2](FINDINGS.md#t-2), CBC suites without encrypt-then-MAC -
> neither on Linux. SIGTERM stops MimirCLI cleanly, at once and with an open input,
> since `1aa24f4` ([C-1](FINDINGS.md#c-1), [C-2](FINDINGS.md#c-2)).
> OpenSSH's sftp and scp go through the same steps over SFTP, with a key for
> every login - and through what is changed under an open session: a grant, a
> login, a lock. They do what they should, since `05f6c88` also with a file whose
> mode is not 0644 ([S-1](FINDINGS.md#s-1)) and with scp's exit code
> ([S-2](FINDINGS.md#s-2)). The old protocol, `scp -O`, is not served.
> Midnight Commander does its daily work over `sftp://` - copy, rename, move,
> delete, view, edit, go on with a copy -, too, and rclone, PuTTY's psftp, WinSCP
> and sshfs go through the steps of a session; rclone's own suite for its SFTP
> backend, fstests, passes. A name that is no UTF-8 is refused since `043d620`
> ([S-3](FINDINGS.md#s-3)), and who writes a file finds it before it is closed
> since `0be72ef` ([S-4](FINDINGS.md#s-4)), which over sshfs cost data now and
> then. On Windows, too, a file can be replaced while somebody downloads it,
> since `c59ffd7` ([F-1](FINDINGS.md#f-1)).
> One-time passwords sign in over SSH, and passwords never; wrong ones are
> counted together with those over HTTP. Five findings are open there
> ([S-5 to S-9](FINDINGS.md#s-5)): what is asked tells which logins have a secret, a
> secret taken away leaves its sessions open, an administrator gets the command
> line without a key, guesses in an open connection are not slowed down, and one
> address can hold all the SSH connections once it has signed in.
> REDbot finds nothing bad in the frontend, the API and WebDAV downloads
> (validators, ranges, caching, browser protection). litmus passes against
> Mimir's `/dav` on all three targets - every sub-test but those of dead
> properties, which Mimir's README declines, each on record with its reason -
> and against the Apache `mod_dav` reference (106 of 106, with its 3 warnings
> on record). Catalogue, test layers and milestones: [PLAN.md](PLAN.md).

## Clone

```powershell
git clone --recurse-submodules https://github.com/Vanaheimr/MimirConformanceTests.git
```

Software the tests build from source is cloned into `~/libs/<name>`, never
into this repository (see [PLAN.md §4.7](PLAN.md#47-externals-cloned-from-source)).

## Run

All commands are run from the root of the clone. The first build runs `npm ci`
and webpack for Mimir's frontend, so Node.js 22.18 or newer has to be on the PATH.

```powershell
dotnet test MimirConformanceTests.slnx --filter "TestCategory!=WSL&TestCategory!=Docker&TestCategory!=KnownIssue"
```

is the gate CI runs. The conformance tests run against every target:
`mimir-inproc` and `mimir-inproc-tls` (Mimir in this process) and `mimir-cli`
(the MimirCLI program, started as a child process with a prepared
configuration folder); `MIMIR_TARGETS` names the ones to use, separated by
commas. The `mimir-cli` target, the SSH and the SFTP tests need the OpenSSH
client (`ssh`, `ssh-keygen`, `sftp`, `scp`) - Windows has it in
`System32\OpenSSH`.
`TestCategory=KnownIssue` runs the tests of open findings. WinSCP's tests
(L2, on Windows) need WinSCP installed (`winget install WinSCP.WinSCP`;
`MIMIR_WINSCP` names another `WinSCP.com`), and are skipped without it. So do
those of PuTTY's psftp, on Windows and Linux (`winget install PuTTY.PuTTY`,
`apt install putty-tools`; `MIMIR_PSFTP` names another one).
The tests of Windows' WebClient - the network drive of the Explorer - need a
certificate for `localhost` that Windows trusts, as WebClient sends HTTP Basic
over HTTPS only, and over HTTPS only to a certificate it trusts. Once per
Windows user (Windows asks to confirm; `-Remove` undoes it):

```powershell
powershell -ExecutionPolicy Bypass -File tools\trust-webclient-certificate.ps1
```

It is for `localhost`, `127.0.0.1` and `::1` only and no certificate
authority; its key stays in `%LOCALAPPDATA%\MimirConformanceTests`. Without it
the WebClient tests are skipped, saying so - and in CI, where Windows Server
has no WebClient.

Midnight Commander's tests run it in a terminal of tmux, in Linux, against the
SSH port. They need Debian's `mc`, `tmux` and `openssh-client` there, and are
skipped without them:

```powershell
wsl -u root -e apt-get install -y mc tmux openssh-client
```

The tests of sshfs need `sshfs` there, and `/dev/fuse`; root is not needed to
mount:

```powershell
wsl -u root -e apt-get install -y sshfs
```

The interop tests need Linux - WSL on Windows (`MIMIR_WSL_DISTRO` picks the
distribution) - with Docker in it, and litmus, cadaver, rclone, REDbot and
testssl.sh there once, each in `~/libs`, at the commit `externals.json` pins
(rclone's release asks for a newer Go than Debian's; Go fetches that
toolchain itself; REDbot gets a Python venv of its own, testssl.sh needs bash
and OpenSSL and nothing built). A WSL
distribution without systemd does not start Docker by itself; after a restart
of WSL, `wsl -u root -e service docker start` does, or the tests of gio,
davfs2 and the reference servers are skipped, saying so:

```powershell
wsl -e sh tools/clone-externals.sh litmus cadaver rclone redbot testssl.sh
```

```powershell
wsl -e sh tools/build-litmus.sh
```

```powershell
wsl -e sh tools/build-cadaver.sh
```

```powershell
wsl -e sh tools/build-rclone.sh
```

```powershell
wsl -e sh tools/build-redbot.sh
```

```powershell
dotnet test interop\MimirInterop.WebDav.Tests -c Release
```

starts the reference servers of `interop/reference-servers/docker-compose.yml`
in Linux and runs litmus against them, and against Mimir's `/dav` on every
target; then cadaver, rclone, gio and davfs2 through the steps of a session
(PLAN §4.4, L2) - over TLS trusting the target's certificate alone. gio and
davfs2 run in a container of `interop/clients` (Debian's packages; davfs2
with FUSE, so the container gets `/dev/fuse` and `SYS_ADMIN`), built on the
first run. For that a target listens on the one address Linux reaches this
machine at: the loopback on Linux and in WSL's mirrored mode; in WSL's NAT mode
Windows' side of the WSL switch, which the Windows firewall has to open for
the test host (as administrator):

```powershell
New-NetFirewallRule -DisplayName "MimirConformanceTests testhost (WSL)" -Direction Inbound -Action Allow -Program "D:\Coding\Vanaheimr\MimirConformanceTests\interop\MimirInterop.WebDav.Tests\bin\Release\net11.0\testhost.exe" -InterfaceAlias "vEthernet (WSL (Hyper-V firewall))"
```

```powershell
dotnet test interop\MimirInterop.Http.Tests -c Release
```

```powershell
dotnet test interop\MimirInterop.Security.Tests -c Release
```

run REDbot against a resource of each kind on every target - the frontend,
the JSON API, downloads over the API and over WebDAV, a 401 and a 404 - with
its active checks (a range, If-None-Match, If-Modified-Since, gzip), through
`tools/redbot-json.py`, which signs in and gives REDbot's notes as JSON; and
testssl.sh once against each target over TLS (protocols, cipher suites,
forward secrecy, the known attacks, the certificate served). What the HTTPS
listener offers is what the platform's TLS stack offers - Schannel on
Windows, OpenSSL on Linux -, so testssl.sh's results hold for the platform
they were measured on. Each of the two projects has a test host of its own,
which needs a rule of its own in WSL's NAT mode (as administrator):

```powershell
New-NetFirewallRule -DisplayName "MimirConformanceTests testhost Http (WSL)" -Direction Inbound -Action Allow -Program "D:\Coding\Vanaheimr\MimirConformanceTests\interop\MimirInterop.Http.Tests\bin\Release\net11.0\testhost.exe" -InterfaceAlias "vEthernet (WSL (Hyper-V firewall))"
```

```powershell
New-NetFirewallRule -DisplayName "MimirConformanceTests testhost Security (WSL)" -Direction Inbound -Action Allow -Program "D:\Coding\Vanaheimr\MimirConformanceTests\interop\MimirInterop.Security.Tests\bin\Release\net11.0\testhost.exe" -InterfaceAlias "vEthernet (WSL (Hyper-V firewall))"
```

and for the SFTP clients in Linux (Midnight Commander, rclone, sshfs):

```powershell
New-NetFirewallRule -DisplayName "MimirConformanceTests testhost Sftp (WSL)" -Direction Inbound -Action Allow -Program "D:\Coding\Vanaheimr\MimirConformanceTests\interop\MimirInterop.Sftp.Tests\bin\Release\net11.0\testhost.exe" -InterfaceAlias "vEthernet (WSL (Hyper-V firewall))"
```

Without them the tests against Mimir in Linux are skipped, saying so.
Windows binds a rule to the adapter the alias names at that moment; when WSL
makes its switch anew (after a restart of Windows or `wsl --shutdown`), the
rules point at an adapter that is gone, and the tests are skipped again. Bind
them to the new one (as administrator):

```powershell
Get-NetFirewallRule -DisplayName "MimirConformanceTests testhost*" | Set-NetFirewallRule -InterfaceAlias "vEthernet (WSL (Hyper-V firewall))"
```

## Layout

| Path | What |
|------|------|
| `src/MimirConformance.Core/` | targets (`IMimirTarget`: Mimir in process, the MimirCLI program), the seeded `Scenario`, `TargetTestBase`, the HTTP API as the README describes it, WebDAV requests and multistatus answers, raw HTTP, the OpenSSH client, the Linux peer runner, the litmus parser |
| `conformance/MimirConformance.HttpApi.Tests/` | the HTTP API against its README and RFC 9110, 6265bis, 6266/8187, 6585, 6797, and against locks taken over WebDAV (RFC 4918) |
| `conformance/MimirConformance.WebDav.Tests/` | Mimir's WebDAV against RFC 4918 and its README: the If header, COPY and MOVE, PROPFIND, the time of change (`Win32LastModifiedTime`, `X-OC-Mtime`), locks and lockdiscovery, status codes |
| `conformance/MimirConformance.CrossProtocol.Tests/` | L3: what the HTTP API and WebDAV see of each other, and SFTP and WebDAV: content, times, names, rights, locks, errors |
| `conformance/MimirConformance.Cli.Tests/` | the MimirCLI program: start from a prepared configuration, banner, SIGTERM; its command line over SSH, and what taking things away does to open sessions |
| `interop/MimirInterop.WebDav.Tests/` | litmus against the reference servers and against Mimir's `/dav` on every target; L2 with cadaver, rclone, gio and davfs2 in Linux, and WinSCP and the WebClient on Windows |
| `interop/MimirInterop.Sftp.Tests/` | L2 over SFTP with OpenSSH's sftp and scp, on Windows and Linux, with psftp on both, with WinSCP on Windows, and with Midnight Commander, rclone and sshfs in Linux; L1 with rclone's fstests; what changes under an open session; one-time passwords, the brake on guessing, the limits on connections |
| `interop/MimirInterop.Http.Tests/` | L1: REDbot against the frontend, the JSON API and WebDAV downloads on every target |
| `interop/MimirInterop.Security.Tests/` | L5: testssl.sh against the HTTPS listener of every target over TLS |
| `interop/clients/` | the container of the L2 clients that need root or a desktop's plumbing: gio with GVfs, davfs2 |
| `interop/reference-servers/` | Docker Compose: Apache `mod_dav`, and what litmus may report besides "pass" for it and for Mimir (`expected/`) |
| `tools/` | cloning and building the externals (litmus, cadaver, rclone, REDbot), running litmus and REDbot (`redbot-json.py`); the WebClient certificate (`trust-webclient-certificate.ps1`) |
| `libs/MimirCLI/` | the code under test, submodule (Mimir, Hermod, Styx inside) |

## License

Apache License 2.0 — the full text is in [LICENSE](LICENSE), and every source
file carries the matching header. © 2010-2027 GraphDefined GmbH.

The code under test — MimirCLI and Mimir in `libs/` — keeps its own license,
the GNU Affero General Public License v3.0.
