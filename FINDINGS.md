# Findings

Deviations of Mimir from its specifications - its own README and the RFCs it
names or relies on - found by this suite. Each has a test that asserts what the
specification says; while the finding is open that test carries
`[Category("KnownIssue")]`, the CI gate leaves it out, and the nightly runs it as
a report.

Revision under test: MimirCLI `64fe889` (Mimir `d095902`, Hermod `8d6ca431`, Styx `a879f9ae`,
MetrologicalCBOR.NET `0337691`, TOTP.NET `e22aef5e`).
A-1 to A-4 were found at MimirCLI `2b9514c` and fixed in `c9ac9072`. litmus against
`/dav`, the lock tests of the API and the own WebDAV probes found nothing at `818028c`; the
cross-protocol tests (API ↔ WebDAV) found X-1 (fixed in `9266bd6`), the L2 tests with rclone, gio,
davfs2, WinSCP and the Windows WebClient W-1, cadaver's listing W-2, WinSCP
W-3, and the WebClient W-4. testssl.sh found T-1 and T-2 in the TLS of the
HTTPS listener on Windows; REDbot found nothing. The CI found C-1 and C-2, both fixed in `1aa24f4`. The first
tests of SFTP, with OpenSSH's sftp and scp, found S-1 and S-2 (2026-12-29); Midnight Commander runs into S-1 as well
(2026-12-30), and found nothing else; both are fixed in `05f6c88`. Every finding still
open was measured again at `64fe889` (2027-01-01) and is unchanged - W-1 with rclone, WinSCP and
the WebClient, not with gio and davfs2, for want of Docker; T-1 and T-2 with OpenSSL's
client against MimirCLI on Windows; testssl.sh itself has not run there yet. rclone, PuTTY's
psftp, WinSCP and sshfs over SFTP (2027-01-01) found S-3 (rclone's own test suite), fixed in `043d620`, and S-4 (sshfs),
fixed in `0be72ef`. The Mimir session found F-1 in a test of its own; it was measured here over every protocol and is fixed in `c59ffd7`.
Signing in over SSH with one-time passwords, the brake on guessing and the limits on connections (2027-01-02) found S-5 to
S-9. SFTP beside WebDAV - content, times, names, rights, locks, errors - found nothing.

| ID | Area | Severity | State |
|----|------|----------|-------|
| [A-1](#a-1) | HTTP API: 401 without a challenge for browsers | spec (MUST) | fixed in `c9ac9072` |
| [A-2](#a-2) | HTTP API: If-Unmodified-Since ignored on PUT | spec (MUST), lost updates | fixed in `c9ac9072` |
| [A-3](#a-3) | HTTP API: some path refusals answer in plain text, not the JSON error | README | fixed in `c9ac9072` |
| [A-4](#a-4) | HTTP API: error messages name the path inside the mount | README, cosmetic | fixed in `c9ac9072` |
| [X-1](#x-1) | HTTP API and WebDAV: a name with `%` and two hex digits is out of reach | README, RFC 3986 | fixed in `9266bd6` |
| [W-1](#w-1) | WebDAV: a move into another mount fails in rclone, gio/GVfs, davfs2, WinSCP and the Windows WebClient | interop - Mimir follows RFC 4918 | open |
| [W-2](#w-2) | WebDAV and API: directories without a time of change claim 1 January 1970 | RFC 9110, cosmetic | open |
| [W-3](#w-3) | WebDAV and WinSCP: an upload keeps no time of change | interop - Mimir follows RFC 4918 | open |
| [W-4](#w-4) | WebDAV and the Windows WebClient: an unavailable mount lists as an empty folder | interop, misleading | open |
| [S-1](#s-1) | SFTP: `put -p` and `scp -p` lose the time of change of a file whose mode is not 0644 - from Windows, of every file; Midnight Commander shows two errors for each | README, interop | fixed in `05f6c88` |
| [S-2](#s-2) | SFTP: scp ends with exit code 1 after every copy, however well it went | RFC 4254 (RECOMMENDED), breaks scripts | fixed in `05f6c88` |
| [S-3](#s-3) | SFTP: a name that is no UTF-8 is stored under another one, and two such files become one | data loss; HTTP and WebDAV refuse it | fixed in `043d620` |
| [S-4](#s-4) | SFTP: who writes a file does not find it until it is closed - with sshfs, what was just written is now and then not there, or lost | interop, data loss | fixed in `0be72ef` |
| [S-5](#s-5) | SSH: what is asked at `keyboard-interactive` tells which logins sign in with one-time passwords | RFC 4256 (SHOULD NOT), such logins can be found out | open |
| [S-6](#s-6) | SSH: a one-time password secret taken away does not end the sessions signed in with it | README, access goes on | open |
| [S-7](#s-7) | MimirCLI: an administrator gets the command line with a one-time password, not with a key only | README, security | open |
| [S-8](#s-8) | SSH: the brake on guessing does not hold in connections that are open | README, 18 guesses rather than 5 | open |
| [S-9](#s-9) | SSH: one address, signed in, can hold all the connections there are | README, denial of service by a login | open |
| [F-1](#f-1) | On Windows, over every protocol: a file somebody is downloading cannot be replaced | a slow reader keeps writers out | fixed in `c59ffd7` |
| [T-1](#t-1) | TLS 1.2 on Windows: the ServerKeyExchange is signed with SHA-1 when a client asks for it | spec (MUST), RFC 9155 | open |
| [T-2](#t-2) | TLS 1.2 on Windows: CBC cipher suites without encrypt-then-MAC | spec (SHOULD NOT), RFC 9325 | open |
| [C-1](#c-1) | MimirCLI: SIGTERM right after "Press Ctrl+C to stop" kills it instead of stopping it | robustness, race at the start | fixed in `1aa24f4` |
| [C-2](#c-2) | MimirCLI: SIGTERM does not stop it while its input is an open, silent pipe | robustness, no clean stop | fixed in `1aa24f4` |

---

## A-1

**A 401 for a browser carries no `WWW-Authenticate` at all.**

RFC 9110 §15.5.2: *"The server generating a 401 response MUST send a
WWW-Authenticate header field containing at least one challenge applicable to
the target resource."* Mimir leaves the Basic challenge out when the request
comes from a browser (`Sec-Fetch-Site`), so that no browser shows its own
password dialog (README) - and with it every challenge.

- Test: `AuthenticationTests.BrowserRequest_401_StillCarriesAChallenge`
- Suggestion: send a challenge of a scheme of Mimir's own to browsers, e.g.
  `WWW-Authenticate: MimirSession realm="Mimir"`. Browsers show their dialog for
  Basic and Digest only, so the README's intent is kept and the MUST is met.
- **Fixed** in `c9ac9072` as suggested: browsers are challenged for
  `MimirSession`, also for a wrong password at `POST session`
  (`BrowserSignIn_WrongPassword_ChallengesForMimirSession`).

## A-2

**`If-Unmodified-Since` on PUT is ignored: a PUT with a date before the file's
`Last-Modified` replaces it (200), where 412 is required.**

RFC 9110 §13.1.4: *"If the selected representation has a last modification
date, the origin server MUST NOT perform the requested method if that date is
more recent than the date provided in the field value."* A client that guards
its writes with dates instead of entity tags overwrites changes made in the
meantime.

- Test: `ConditionalRequestTests.Put_IfUnmodifiedSince_Earlier_Is412`
- `If-Match` (the README's way) works, including the lost-update case:
  `ConditionalRequestTests.Put_IfMatch_LostUpdateIsPrevented` passes.
- **Fixed** in `c9ac9072`: 412; on a file that does not exist the field is
  passed over, as §13.1.4 says.

## A-3

**Paths that Hermod's request-target check refuses - an encoded `/` or `\`
inside a segment, a control character - are answered with 400 and a plain-text
body ("Encoded path separators are not accepted in request-target paths."),
not with the JSON error the README promises.**

Mimir README: *"Errors are `{"error": "NotFound", "message": "..."}` with the
status code that fits: `400` for a path that is none."* The status is right and
the request is refused - only the body is not the API's. A client that parses
every API error as JSON fails on these.

- Test: `PathAndNameTests.PathThatIsNone_Is400_WithTheJsonErrorBody` (encoded
  slash, encoded backslash, control character); a device name and a trailing
  dot reach Mimir and get the JSON body.
- Where to fix: Mimir, by shaping Hermod's request errors below `/api` (or
  Hermod, by letting an application format them).
- **Fixed** in `c9ac9072` (Hermod `bc8ad0fd`, the new hook
  `AHTTPServer.FormatRefusal`): 400 `{"error": "InvalidPath", ...}`; the test
  now asserts the error code too.

## A-4

**The message of an error below a mount names the path inside the mount, not
the path the login sees.** A PUT to `/shared/no-such-folder/x.txt` answers
*"There is no directory '/no-such-folder' to write 'x.txt' into."*

Mimir README: *"a path after a route is a path of the virtual file system as
the login sees it"* - the file browser shows this message to the user, who has
no `/no-such-folder`. (Errors on made-up directories already name the full
path: *"There is no directory '/private' to put 'new.txt' into."*)

- Test: `ModificationTests.ErrorMessage_NamesThePath_AsTheLoginSeesIt`
- **Fixed** in `c9ac9072`, with one wording for a missing directory
  everywhere: *"There is no directory '/shared/x' to write 'y.txt' into."*
  (mkdir: "to make 'y' in", move: "to move 'y' into"); the test asserts the
  sentence.

## X-1

**A name with `%` followed by two hex digits - `copy%20of.txt`, `50%AB.pdf` -
can be neither written nor read nor removed over HTTP: the API and WebDAV both
answer 400, "Double-encoded request-target path data is not accepted."**

`VirtualPath` takes `%` in a name (it refuses `/\:*?"<>|`, control characters,
device names, trailing dots), and the README says a path after a route is
*"a path of the virtual file system as the login sees it, each segment
percent-encoded on its own"* - `copy%20of.txt` is sent as `copy%2520of.txt`
(RFC 3986 §2.1, §2.4). Hermod's request-target check
(`HTTPRequest.cs`, `ContainsPercentTriplet`) refuses every segment that still
holds a percent triplet once decoded, as a guard against decoding twice. Names
like these are common in the wild: browsers and mail programs save `%20` into
file names. A file of such a name that is already in a mount's directory would be
listed by the API and by PROPFIND, but no request would reach it - and SFTP
(Mimir's phase 8) will make such names, which HTTP then cannot serve.

- Test: `ApiAndWebDavTests.ANameWithAPercentTriplet_IsANameLikeAnyOther`
  (`%20`, `%AB`); a lone `%` (`100%`) round-trips -
  `Names_ArriveAsTheyWereSent`.
- The guard is right where a route is decoded twice; Mimir decodes each
  segment once (`Uri.UnescapeDataString` per segment in `MimirServer.Files.cs`
  and `MimirServer.WebDAV.cs`), so for `/api` and `/dav` it refuses names
  rather than attacks.
- Suggestions: let an application turn the check off for its routes (as
  `FormatRefusal` lets it shape the answer), or have `VirtualPath` refuse a
  percent triplet in names too, so that no protocol can make what HTTP cannot
  reach - and say so in the README.
- **Fixed** in MimirCLI `9266bd6` (Mimir `2ff3398`, Hermod `64cf1f37`) as first
  suggested: below `/api/`, `/dav/`, `/files/` and `/s/` a segment is decoded once
  and may then hold a percent triplet; the README says so. Measured on Windows and
  Debian (2027-01-01), on all three targets: such files are written, listed, read,
  moved and removed, and `copy%20of.txt` and `copy of.txt` are two files
  (`ANameIsDecodedOnce_NotTwice`). `..` and `/` encoded twice are a name that is not
  there, 404, and no way out of a mount
  (`PathAndNameTests.EncodedTwice_IsANameThatIsNotThere`), over the API and WebDAV.

## W-1

**A move from one mount into another fails in every general-purpose client
tested: rclone, gio/GVfs (what Nautilus, Thunar, Nemo and GTK file dialogs
use), davfs2 (a mounted file system, so `mv` and every program on it),
WinSCP, and the Windows WebClient (a network drive in the Explorer, so every
Windows program on it).
Mimir answers the MOVE 502; none of them falls back to copy and delete.
Nothing is moved, nothing lost.**

| Client | What the person sees |
|---|---|
| rclone v1.76.1 `moveto` | retries, then "copy call failed: ... are in different places (/shared and /home): copy, then remove, instead of moving.: 502 Bad Gateway" |
| gio / GVfs 1.57 `gio move` | "HTTP Error: Bad Gateway" |
| davfs2 1.7.1, `mv` on the mount | "Input/output error" |
| WinSCP 6.5.7 `mv` (and dragging between its remote panels) | "Error moving file ... 502 Bad Gateway" |
| Windows WebClient (Windows 11 26300), `MoveFileEx` on `\\localhost@SSL@port\dav` | "A device attached to the system is not functioning." (`ERROR_GEN_FAILURE`) |
| cadaver 0.28 `move` | "502 Bad Gateway" - a tool for people who know WebDAV, and it says so |

Mimir does what its README and RFC 4918 §9.9.4 say: *"502 (Bad Gateway) - This
may occur when the destination is on another server, repository, or URL
namespace ... The client may wish to try GET/PUT and PROPFIND/PROPPATCH
instead."* The clients do not:

- rclone falls back to copy and delete only when a backend says
  `fs.ErrorCantMove`, which its WebDAV backend never says for a status - and
  it lists 502 among the codes to retry (`backend/webdav/webdav.go`,
  `retryErrorCodes`), so with its default retries the failure also takes a
  while.
- GIO's `g_file_move` copies and deletes only when the backend says
  `G_IO_ERROR_NOT_SUPPORTED`; GVfs' WebDAV backend reports a 502 as an HTTP
  error.
- `mv` copies and deletes when `rename(2)` says `EXDEV`; davfs2 says `EIO`.
- WinSCP reports the error and stops.
- `MoveFileEx` with `MOVEFILE_COPY_ALLOWED` (what .NET's `File.Move` and
  the Explorer use) copies and deletes when the file system says
  `ERROR_NOT_SAME_DEVICE`; the WebClient's redirector says
  `ERROR_GEN_FAILURE`.

Tests: `*.Move_AcrossMounts_EndsAsCopyAndDelete` of `RcloneTests`, `GioTests`,
`DavfsTests`, `WinScpTests` and `WebClientTests` (KnownIssue);
`.Move_AcrossMounts_LosesNothing` of `GioTests`, `DavfsTests`, `WinScpTests` and
`WebClientTests` and `CadaverTests.Move_AcrossMounts_Fails_CopyDoesIt`
show that nothing is lost; a copy across mounts works in every client.

Not a deviation of Mimir from RFC 4918 - but the person who drags a file from
`/shared` to `/home` in a file manager gets an error, whatever the client -
five of five.
Ways out:
- **Mimir moves across mounts as copy and delete itself**, for WebDAV at
  least. Its README declines it on purpose (a move that is not atomic, and
  can fail halfway); with five clients of five it may be worth weighing
  again.
- Each client upstream: 502 on MOVE as "cannot move" (rclone), as
  `NOT_SUPPORTED` (GVfs), as `EXDEV` (davfs2), as a reason to copy and
  delete (WinSCP); the WebClient is Microsoft's, and unlikely to change.
- At the least, the README names the clients that do not fall back.

## W-2

**The root, a directory of Mimir's own such as `/teams`, and a mount whose
directory is missing (`/unavailable`) claim 1 January 1970 as their time of
change: `DAV:getlastmodified` "Thu, 01 Jan 1970 00:00:00 GMT", and the API's
`"modified": "1970-01-01T00:00:00.0000000+00:00"`.**

cadaver's `ls` of `/dav/` shows it as it is: `teams 0 Jan 1 1970`; a file
manager shows the date a server gives, and a sync client compares it. Nobody changed anything in 1970 - the date is a stand-in
(`FileSystemView.cs`: `DateTimeOffset.UnixEpoch` in `VirtualDirectory`, and
for a mount whose storage gives no stat).

RFC 4918 §15.7 makes `DAV:getlastmodified` the `Last-Modified` a GET would
give, and RFC 9110 §8.8.2 asks for the time the representation was last
changed - a date that never was is neither. The property is not required:
RFC 4918 lets a resource go without it.

- Test: `PropFindTests.ADirectoryWithoutATimeOfChange_DoesNotClaim1970` (the
  root, `/teams`, `/unavailable`; WebDAV and the API, as the listing of the
  root shows them). A missing mount asked for itself answers 503, as it should.
- Suggestions: leave `getlastmodified` out for these (404 in its propstat, as
  for `getcontentlength` of a directory) and `"modified"` null in the API; or
  give a time that is true - the newest of the mounts below a directory of
  Mimir's own, the server's start for the root.
- Severity: cosmetic, and the same in every protocol - the value comes from
  the virtual file system, so SFTP will show it too.

## W-3

**WinSCP's `put -preservetime` - and its default, "preserve timestamp", in
every upload from its panels - keeps no time of change: the file has the time
of its upload. WinSCP sets the time with a `PROPPATCH` of `DAV:getlastmodified`
after the `PUT`; Mimir refuses it (403, "Mimir keeps no properties but its
own; this one cannot be set."), and WinSCP lets it go without a word - its log
says "Preserving timestamp failed, ignoring".**

Mimir is within RFC 4918 here: §15.7 says `getlastmodified` *SHOULD be
protected*, and Mimir's README says it sets the time of change through
Windows' `Win32LastModifiedTime` and ownCloud's `X-OC-Mtime` only. But WinSCP
is the WebDAV client many Windows users have, and a synchronisation by time
(`synchronize`, its default criterion) then takes every uploaded file for
newer than the local one it came from.

- Tests: `WinScpTests.PreserveTime_KeepsTheTimeOfChange` (KnownIssue);
  `PreserveTime_TheUploadSucceedsAllTheSame` shows the upload is not harmed.
- rclone's `owncloud` vendor sends the same `PROPPATCH`, and when it is
  refused uploads again with `X-OC-Mtime`; WinSCP has no such way back.
- Suggestion: take a `PROPPATCH` that sets `DAV:getlastmodified` to an RFC 1123
  date as a time of change, as `Win32LastModifiedTime` is - a deliberate step
  beyond the SHOULD, for the clients that do it. Or keep the refusal, and
  name WinSCP in the README among the clients that keep no time.

## W-4

**Through the Windows WebClient - a network drive in the Explorer - an
unavailable mount looks like an empty folder. Mimir lists `/unavailable` in
`/dav/` as a folder like any other (`207`, its propstat `200 OK`), and answers
503 for the folder itself; but for about a minute after the WebClient listed
`/dav/`, a listing of `/unavailable` comes back empty, with no error. After
that minute it fails, as it should ("A device attached to the system is not
functioning.").**

The Explorer lists a folder's parent before it opens the folder, so the
person who opens the drive and then the folder of a disk that is not there
sees it empty, as if its files were gone. Writing, making a folder and reading
in it fail at once, so nothing is lost - but an empty folder is the wrong
answer to "where are my files?". The minute is the WebClient's cache of what
it learnt from the parent listing (`FileInformationCacheLifeTimeInSec`, 60 s
by default).

- Tests: `WebClientTests.Unavailable_ListedAfterItsParent_IsNotEmpty`
  (KnownIssue); `Unavailable_AnswersAtOnce` shows that writing, making a
  folder and reading fail at once.
- Not a deviation from RFC 4918 - the 503 is right, the WebClient takes the
  cached entry over it. The other clients tested (cadaver, rclone, gio,
  davfs2, WinSCP) report the 503.
- Suggestion, untested against the WebClient: in the listing of the parent,
  answer for an unavailable mount with its own status - a `DAV:response`
  with `<d:status>HTTP/1.1 503 Service Unavailable</d:status>` instead of a
  propstat (RFC 4918 §14.24 allows a response per member with a status of
  its own) - or leave it out of the listing while it is unavailable. Either
  would also answer [W-2](#w-2) for `/unavailable`, which now claims 1970.

---

## S-1

**`put -p` and `scp -p` lose the time of change of every file whose mode is not
the 0644 Mimir shows - from Windows, of every file; and `scp -r` reports an
error for every folder whose mode is not 0755.**

Mimir's README, "SFTP": *"SETSTAT sets the size and the time of the last change -
on an open file, at the moment it is written, which is what `put -p` needs"* -
and: *"a mode other than the one shown is refused, and then nothing of the
request is done."* OpenSSH sends both in one request: mode and time of the local
file. So the second sentence takes back what the first one promises.

- Tests: `OpenSshSftpTests.PutP_OfAFileWithAnotherMode_KeepsTheTimeOfChange`,
  `OpenSshScpTests.PreserveTime_Up_OfAFileWithAnotherMode` - on Linux with 0755
  (a script), 0664 (umask 002) and 0600 (umask 077), on Windows with any file -
  and `OpenSshScpTests.ATree_WithFoldersOfAnotherMode_GoesUpWithoutAnError`. With
  0644 the time is kept: `PutP_KeepsTheTimeOfChange`, in the gate on Linux.
- What the user sees: `remote fsetstat: Operation unsupported`; the file is there
  with the time of its upload. sftp ends with 0 all the same. scp reports an
  error; `scp -r` does so without `-p`, too, as it gives each folder it makes the
  mode of the local one.
- Measured with OpenSSH 9.5p2 (Windows) and 10.0p2 (Debian 13), at `cad8bee`. An
  OpenSSH server takes mode and time and says nothing.
- **Midnight Commander** (4.8.33, libssh2 1.11.1, Debian 13, at `1aa24f4`,
  2026-12-30) stops at every such file with two errors to answer: "SFTP Protocol
  Error 8 (-31)", then "Cannot chmod target file ... Success (0)" with Ignore,
  Ignore all, Retry and Abort; for a folder that is not 0755 with the first of
  them. "Preserve attributes", which sends the mode, is on by default. The file is
  whole, and after "Ignore" it has its time of change, too: mc sends the mode and
  the time in two requests. OpenSSH's own server on the same machine: no error for
  any of them. Tests:
  `MidnightCommanderTests.ACopy_Up_OfAFileWithAnotherMode_WithoutAnError`, which
  looks at the bytes and the time as well, and
  `ATree_WithFoldersOfAnotherMode_WithoutAnError`.
- Suggestion: take a mode silently where the login may write, as an OpenSSH server
  takes it, and set the time and the size. That serves sftp, scp and mc.
- Corrected on 2026-12-30: this entry first suggested to refuse only a request that
  asks for nothing but the mode or the owner. That would help sftp and scp, but not
  mc, whose request for the mode asks for nothing else. Read in mc's source, not
  tried: mc passes over the status `FAILURE` for a mode or a time without a word,
  but not over `OP_UNSUPPORTED`, which Mimir sent.
- **Fixed** in MimirCLI `05f6c88` (Mimir `766b295` and `0c95d4a`): another mode is
  passed over without a word where the login may write, and the time and the size
  are set; where it may not write it is `Permission denied`. The README says so
  now, too: a `chmod` *"seems to work, but changes nothing"* -
  `OpenSshSftpTests.ModesAndOwners_AreNotKept` and
  `AnotherMode_WhereTheLoginMayNotWrite_IsRefused`. Measured on 2026-12-31 with
  OpenSSH on Windows 11 and Debian 13 and with mc on Debian: no error, and the
  time is kept. The tests are in the gate, those with mc in the nightly.

## S-2

**After every copy `scp` ends with exit code 1, however well it went.**

The file arrives whole, scp prints nothing - and `echo $?` says 1. Every script
that asks (`scp ... && ...`, `set -e`, a CI job) takes the copy for failed.

- Why: when the SFTP subsystem ends, Mimir closes the channel without an
  `exit-status`. ssh then reports "Exit status -1" and ends with 255, and scp,
  which asks ssh how it ended, makes a 1 of it. RFC 4254 §6.10: *"Returning the
  status is RECOMMENDED."* sftp does not ask, and ends with 0.
- Test: `OpenSshScpTests.ACopyThatWentWell_EndsWithZero`, up and down;
  and every other copy with scp that is to go well.
- Measured outside the suite as well, in WSL at `cad8bee`: `scp` up and down 1,
  `ssh -s ... sftp` with its input at its end 255. Against OpenSSH's own server on
  the same machine: 0 and 0.
- Where it comes from: Hermod. Since `73beb66d` its `SshServer` sends an
  exit-status for every subsystem (`ServeSubsystemAsync`) - but the SFTP one has a
  way of its own (`ServeSftpAsync`), which sends none. The same on Hermod's master
  (`ac52095d`).
- Suggestion: send `exit-status` 0 there, too, when the client has ended the
  session, before the channel is closed.
- **Fixed** in MimirCLI `05f6c88` (Hermod `f2a4b4a0`) as suggested. Measured on
  2026-12-31 with scp on Windows 11 and Debian 13: 0 after every copy. The tests are
  in the gate.

## S-3

**A file whose name is no valid UTF-8 is stored under another name, without a word - and two such
files become one.**

SFTP version 3 sends names as bytes. Files from an old disk, or out of an old archive, have names
in Latin-1, and Linux does not mind. Mimir takes each byte that is no UTF-8 for U+FFFD: `na\xFEme`
and `na\xFFme` are both stored as `na�me`, the second over the first. `scp -r` of a folder with both ends
with 0, and one file is gone.

- What should happen: Mimir's README has every name go through `VirtualPath`, which refuses what
  cannot be stored as it is. Over HTTP and WebDAV the same names are `400` ("The request-target
  contains invalid UTF-8 percent-encoding."). Over SFTP they should be refused as well.
- Tests: `SshfsTests.NamesThatAreNoUtf8_AreRefused_NotChanged`, which needs Linux, and for the gate
  `OpenSshSftpTests.ANameThatIsNoUtf8_IsRefused_AndMeansNoOtherFile`, on both SFTP targets.
- Measured at `05f6c88` on Debian 13 (2027-01-01) with scp: three files sent, `na\xFEme.txt`,
  `na\xFFme.txt` and `\xE4rger.txt`; exit code 0; two files on the server, the first with what was in
  the second. OpenSSH's sftp-server keeps the names as they are. The same with curl: `PUT` of
  `na%FEme.txt` is 400 over the API and over `/dav`.
- At `9266bd6` (2027-01-01) unchanged: the test is red on both targets, from Windows and on Debian.
- How it was found: rclone's fstests, `FsEncoding/invalid_UTF-8`.
- Where it comes from (read in the code): Hermod's `SshPacketReader.ReadString` decodes with
  `Encoding.UTF8`, which replaces what it cannot decode, and its `SftpServer` reads every path with
  that.
- Suggestion: decode paths strictly (`new UTF8Encoding(false, true)`) and answer
  `SSH_FX_BAD_MESSAGE` or `SSH_FX_FAILURE` with the reason, as for the other names that are refused.
- Worse than it says above: such a name also meant a file that was there before. With a `na�me.txt`
  in the folder, the one with U+FFFD in its name, `put` to `na\xFEme.txt` ended with 0. Seen at `9266bd6`
  with OpenSSH's sftp, on Windows and Debian (2027-01-01), when the new test was run against it.
- **Fixed** in MimirCLI `043d620` (Hermod `ddb5d7f3`) as suggested: a path that is no valid UTF-8 is
  refused before the file system is asked, and the README says so. Measured on Windows and Debian
  (2027-01-01), on both SFTP targets: `put`, `mkdir`, `rename` from and to such a name, `get` and `rm` all
  fail, nothing is stored, the file with U+FFFD stays as it was, and the session goes on; three such
  names, each of which was red at `9266bd6`. `scp -r` from Debian of the three files above and a `grün.txt`:
  an error for each of the three, exit code 1, and `grün.txt` arrives.

## S-4

**Who writes a file over SFTP does not find it until it is closed. With sshfs that means: what a
program has just written and closed is now and then not there when it is opened again - and can be
lost.**

Mimir's README: a file *"becomes the file when the client closes it, all of it at once. Until then
everybody else reads what it was."* That is a good rule for everybody else. But it holds for the
session that writes as well, and sshfs is such a session: for a whole machine, with many programs.

- On a local disk, and over OpenSSH's sftp-server, a second `open` sees what the first one wrote.
  Over Mimir a new file is "No such file or directory", and an old one has its old content. Where
  both write, each writes a version of its own, and the last `CLOSE` wins.
- It needs no two programs. Linux sends the `CLOSE` of a file in the background, after the
  program's `close()` has returned, and sshfs works with several threads: the next `OPEN` can
  overtake it. sshfs's own log shows it, for `printf one > t; printf two >> t`: `[00015] WRITE`,
  `[00016] OPEN`, `[00018] CLOSE` - the second command ended with "No such file or directory", and
  the file had `one` in it.
- Test: `SshfsTests.AFileBeingWritten_IsThere_ForTheOneWhoWrites` - two handles in one
  mount, so that it does not depend on chance. Since the fix also `UnfinishedFileTests`, request by request
  (`RawSftp`) and in the gate, and `SshfsTests.OneProgramAfterTheOther_WithSeveralThreads`.
- How often, measured at `05f6c88` on Debian 13 with sshfs 3.7.3 (2027-01-01), a small file written,
  closed and opened again: not there in 6 of 1,818 times. With `sshfs -s`, one thread: in none of
  1,793. Against OpenSSH's sftp-server, with many threads: in none of 4,906. From Windows, with
  sshfs in WSL, two of six runs of `RandomAccess_ReadsWhatWasWritten` (some 80 reopenings each)
  found the file as it was before the last `close`.
- At `9266bd6` and `043d620` (2027-01-01) unchanged: the test is red on both targets, from Windows and on Debian; how
  often the race is lost was not counted again.
- Mimir answers the requests in the order they arrive (read in the code: Hermod's `SftpServer`
  takes one at a time). The order is the client's, and with a server that writes straight into the
  file it does not matter.
- Mimir's README has sshfs under "Tested with": *"all as on a local disk"*. In one program after the
  other, mostly so.
- What helped until then: `sshfs -s`. The suite's other tests with sshfs mount like that; with it, tar,
  rsync, git and a thousand random reads and writes went without an error.
- Suggestion: let all handles of one session that have a file open share its unfinished version,
  and let `STAT`, `OPEN` and `READDIR` of that session show it; for everybody else nothing changes.
- **Fixed** in MimirCLI `0be72ef` (Mimir `505262b`) as suggested, and a little further: each close makes the
  file what is written by then, and it can be renamed and removed before it is closed. The README says so.
  Measured on Windows and Debian (2027-01-01), on both SFTP targets: `UnfinishedFileTests` is green, and
  red in each of its tests at `9266bd6`. With several threads in sshfs, 8 programs at once, in
  Debian: nothing was missing in 96 files written, appended to, read, moved and removed on each target. At
  `9266bd6` the same lost what was appended, or did not find the file, on one target, and did not end
  within its 4 minutes on the other, the machine being busy. That each step takes some
  100 ms there, with OpenSSH's sftp-server less than one, is no fault: Mimir has a file on the disk
  (`fsync`, some 40 ms on that machine) before it says that it is closed.

## S-5

**What the SSH server asks at `keyboard-interactive` tells whether a login exists and has a one-time
password secret.**

RFC 4256 §3.1: the server SHOULD NOT answer with a failure where that is for the user name, but ask as
it would ask the others, and fail then. *"The goal is to make it impossible to find valid usernames by
comparing the results when authenticating as different users."*

- Measured at `64fe889` (2027-01-02) with OpenSSH 9.5p2 on Windows 11 and 10.0p2 on Debian 13, on both SFTP
  targets. alice, who has a secret, is asked "One-time password:". bob, a login without one, and a name
  that is no login are not asked anything; the method fails at once.
- It costs nothing to try: a name that is not asked is not counted by the brake on guessing either, and is no
  warning for fail2ban (read in the code: `MimirSshServer.Audited`). What one learns is the names
  of those who sign in with one-time passwords, not of every login.
- Test: `OneTimePasswordTests.WhatIsAsked_DoesNotTell_WhichLoginsThereAre` (KnownIssue).
- Suggestion: ask everybody, with the same question, and let the answer fail where there is no secret -
  and count it as a wrong one. OpenSSH's client tries `keyboard-interactive` by itself once its keys are not taken;
  an attempt that is broken off there, without an answer, should go on counting for nothing.
- Not compared with OpenSSH's sshd: it asks over PAM, which needs root.

## S-6

**A one-time password secret taken away leaves the sessions open that were signed in with it.**

Mimir's README, "SSH": *"Taking the secret away ends what signed in with it, as for a key."* A key's
sessions end at once.

- Measured at `64fe889` (2027-01-02), Windows 11 and Debian 13, both SFTP targets: the secret is taken away (at
  MimirCLI's prompt with `user totp admin remove`), and ten seconds later the SFTP session still is open and
  answers as before. Nobody signs in with it any more, as it should be.
- Cause, read in the code: `MimirSshServer.Start` listens to `Accounts.Changed` and `SshKeys.Changed`, but not
  to `TotpSecrets.Changed`. The check itself knows the case (`WhyNotSignedIn`), so that it takes effect with the
  next change of the login or its keys.
- Test: `OneTimePasswordTests.TheSecretTakenAway_EndsItsSessions_AndNoOthers` (KnownIssue).
- To decide: what a *new* secret in place of the old one means for the sessions of the old one. MimirCLI says at
  the prompt *"what signed in with that does not any more"*; the check asks only whether there is a secret.

## S-7

**An administrator gets MimirCLI's command line with a one-time password.**

MimirCLI's README says twice that it takes a key: *"It is for the logins of `@admins`, and only with a
key"*, and *"the command line takes `@admins` with a key only"*.

- Measured at `64fe889` (2027-01-02), Windows 11 and Debian 13: `ssh -tt` as admin, with no key and a one-time
  password at `keyboard-interactive`: "signed in as 'admin'", and the prompt.
- It matters as the command line can do everything - logins, mounts, keys -, and a one-time password is the weaker
  proof: it can be read by a server that only claims to be this one, and used for up to a minute and a half.
- Cause, read in the code: `WhyNotShell` asks for the group, not for the method.
- Test: `OneTimePasswordTests.TheCommandLine_IsNotForAOneTimePassword` (KnownIssue).
- Suggestion: refuse the shell where the method is not `publickey` - or, if it is meant to be so, say it in the README.

## S-8

**In an SSH connection that is open already, the brake on guessing does not hold.**

MimirCLI's README: five wrong secrets cost nothing, *"after them the address waits 1 second for its next
attempt, then 2, 4 and so on"*. Over SSH that is asked when a connection comes, and not again.

- Measured at `64fe889` (2027-01-02), Windows 11 and Debian 13, both SFTP targets: three connections at once, as
  many as an address may have, with six attempts each: 18 wrong one-time passwords within 0.1 to 1.2 seconds,
  each of them looked at. With the wait, there would have been six or seven.
- After that the brake holds: the address waits a quarter of an hour, and then has another 18 (read in the code:
  `LoginThrottle`).
- For 12 characters out of 62 that makes no difference, so it weighs little. It is what the README says,
  and a shorter secret would be another matter.
- Test: `SshThrottleTests.TheBrake_HoldsInConnectionsThatAreOpen` (KnownIssue).
- Suggestion: ask the brake before each answer is looked at, and end the connection where the address has to wait.

## S-9

**One address can hold all the SSH connections there are, once it has signed in.**

Mimir's README: *"One address has at most 100 connections open at once (...), so that it cannot hold all
there are; over SSH, at most 3 that have not signed in yet."* MimirCLI's: *"An address holds 100 connections
at most."*

- Over HTTP it is so (`ConnectionLimitTests`): the 101st is closed, and another address is answered.
- Over SSH 100 is the limit of the whole server. Measured at `64fe889` (2027-01-02), Windows 11 and Debian 13,
  both SFTP targets: alice opens 100 connections from one address with her key. bob, from another address, is turned
  away: "kex_exchange_identification: read: Connection reset". So is the administrator, whose command line is
  on the same port (concluded, not measured).
- It takes a login, and its key or secret. The three that have not signed in are counted as the README says
  (`SshConnectionLimitTests.ThreeThatHaveNotSignedIn_AndNoFourth`).
- Cause, read in the code: Hermod's `SshServerLimits` has `MaxConnections`, 100 and for all, and no limit for an
  address.
- Test: `SshConnectionLimitTests.OneAddress_CannotHoldAllThereAre` (KnownIssue).
- Suggestion: a limit per address, or per login, well below that of the server.

## F-1

**On a Windows server, a file that somebody is downloading cannot be replaced, over any protocol.**

Windows does not rename over a file that is open, even where its reader lets it be deleted, as Mimir
does. So whoever downloads slowly keeps everybody else from writing the file, and a reader needs no
right to write for that.

- What should happen: what it does on Linux. Mimir's README has a file "put in place once complete",
  and until then "everybody else reads what it was"; nothing says that a reader is in the way.
- Found by the Mimir session over SFTP. Measured here at `043d620` (2027-01-01) with a download of 60 MiB
  that was not read to its end. Windows 11: `PUT` over the API is 403 ("AccessDenied", "Access to the path is
  denied."), over WebDAV 403, and sftp's `put` ends with "close remote: Permission denied"; the file
  stays as it was, and the download is whole. `DELETE` and `rm` work. Debian 13: all of it works.
- Tests: `ApiAndWebDavTests.AFileBeingDownloaded_IsReplaced_AndTheDownloadEndsWithWhatItWas` (the API's
  `PUT` and move, WebDAV's `PUT` and `MOVE`) and `OpenSshSftpTests.AFileBeingDownloaded_IsReplaced` (`put` and
  `rename`).
- **Fixed** in MimirCLI `c59ffd7` (Mimir `d095902`): Mimir now has Windows rename as Linux does (NTFS and ReFS,
  Windows 10 and newer), and the README says so. Measured on Windows and Debian (2027-01-01), on all three
  targets: replaced, and the download ends with all of what the file was. sftp's two were red at
  `9266bd6` on Windows.

## T-1

**Over TLS 1.2, Mimir signs its ServerKeyExchange with ECDSA and SHA-1 when a
client offers nothing else.**

RFC 9155 §4: *"Servers MUST NOT include MD5 and SHA-1 in ServerKeyExchange
messages."* testssl.sh offers each signature algorithm on its own and lists
`ECDSA+SHA256 ECDSA+SHA384 ECDSA+SHA512 ECDSA+SHA1` as accepted; OpenSSL's
client, offering only `ECDSA+SHA1` (at security level 0, as current clients
no longer offer it otherwise), completes the handshake with
`Peer signing digest: SHA1`.

- Test: `TestsslTests.Tls12_SignsWithNoSha1` (KnownIssue), on `mimir-inproc-tls`
  and `mimir-cli`.
- No current client offers SHA-1 alone, so a real client gets SHA-256 or
  better; the SHA-1 signature is what a downgrade would aim for.
- Where it comes from: Hermod's `TCPConnection` sets the protocols (TLS 1.2
  and 1.3) and nothing else; the signature algorithms are those of the
  platform's TLS stack - here Schannel on Windows 11. .NET offers no setting
  for them per connection; Windows configures them for the whole machine.
- Windows only: on Linux, where .NET uses OpenSSL, the server refuses a client
  that offers SHA-1 alone (`handshake failure`, alert 40), and the test passes
  on both TLS targets - the nightly's Ubuntu leg of 2026-12-21, at `818028c`.
- Suggestion: say in MimirCLI's README which TLS configuration it relies on,
  and how to harden it on Windows; or, where .NET allows it, restrict it in
  Hermod.

## T-2

**Over TLS 1.2, Mimir offers four CBC cipher suites
(`TLS_ECDHE_ECDSA_WITH_AES_{128,256}_CBC_SHA{,256,384}`), and negotiates no
encrypt-then-MAC.**

RFC 9325 §4.2 (BCP 195): *"A cipher suite that operates in CBC (cipher block
chaining) mode ... SHOULD NOT be used unless the encrypt_then_mac extension
[RFC7366] is also successfully negotiated."* The server's extensions have no
`encrypt_then_mac` (#22). testssl.sh rates the CBC suites "obsoleted" and
LUCKY13 "potentially vulnerable" (both LOW).

- Test: `TestsslTests.Tls12_OffersNoCbc_WithoutEncryptThenMac` (KnownIssue).
- The server orders its suites, AES-GCM first, so every client simulated by
  testssl.sh - browsers, Java, OpenSSL, Android, Apple Mail - gets AES-GCM or
  TLS 1.3; a CBC suite is chosen only by a client that offers nothing better.
- Same cause as [T-1](#t-1): Schannel's defaults on Windows. On Windows .NET
  rejects a `CipherSuitesPolicy`; the suites are switched off for the whole
  machine (`Disable-TlsCipherSuite`).
- Windows only: on Linux OpenSSL negotiates encrypt-then-MAC, which is what
  RFC 9325 asks for, and the test passes on both TLS targets - the nightly's
  Ubuntu leg of 2026-12-21, at `818028c`. Hermod could still pass a
  `CipherSuitesPolicy` of AEAD suites only there.
- Everything else testssl.sh checks is in order on both targets: TLS 1.2 and
  1.3 only, no NULL, anonymous, export, RC4, 3DES or other weak suites,
  forward secrecy for every suite (ECDHE only, no RSA key transport, no
  finite-field DHE), secure renegotiation and none initiated by the client,
  no compression (CRIME, BREACH), none of Heartbleed, CCS, Ticketbleed,
  ROBOT, POODLE, SWEET32, FREAK, DROWN, Logjam, BEAST, Winshock - overall
  grade A+.

## C-1

**MimirCLI says "Press Ctrl+C to stop" before it can be stopped: a SIGTERM in
that moment kills it.**

`RunUntilStopped()` writes the line first and registers its handler for SIGTERM
(and Ctrl+C) after it. A signal in between meets the default action: the process
ends with 143 instead of 0, without "Shutdown requested" and without closing
anything down. The line is the last of the start, so whoever starts MimirCLI from
a script takes it as "ready", as this suite does.

- Test: `ProgramTests.SigTerm_AtTheReadyLine_StopsItCleanly` (KnownIssue; not on
  Windows, which has no SIGTERM), with the input at its end, so that
  [C-2](#c-2) has no part in it. It is a race, so the test passes now and then.
  `SigTerm_StopsItCleanly` sends the signal a second later and stays in the gate.
- Measured on Debian (WSL) at `cad8bee`: sent at once, 20 of 20 runs were killed,
  whether the input was a silent pipe or at its end; with the input at its end
  and the signal 0.1 s or 1 s later, 16 of 16 ended with 0.
- Corrected on 2026-12-28: this entry said the same of `da4ebc7` for any input.
  The script behind it closed the program's input right after the signal, and so
  hid C-2.
- It turned the CI red on 2026-12-14 (`b6337f4`) and 2026-12-15 (`325116f`) and
  the nightly on 2026-12-21, all at `818028c`; the order is the same at `cad8bee`.
- In practice it takes a stop within a moment of the start.
- Suggestion: register both handlers before the line is written.
- **Fixed** in MimirCLI `1aa24f4` as suggested. Measured on Debian (WSL): SIGTERM at
  once, 0.1 s and 1 s after the line, 15 of 15 ended with 0 and "Shutdown requested".
  The test is in the gate.

## C-2

**While its input is a pipe that is open and silent, MimirCLI does not stop on
SIGTERM.**

Started without a terminal, MimirCLI reads commands from its input, one per line.
While it waits for the next line, SIGTERM is taken and nothing comes of it: no
"Shutdown requested", and the server runs on until a line arrives, the input
ends, or somebody sends SIGKILL - which closes nothing down.

- Test: `ProgramTests.SigTerm_WhileItsInputIsOpen_StopsItCleanly` (KnownIssue; not
  on Windows). `SigTerm_StopsItCleanly` has its input at its end, as under
  systemd, and stays in the gate.
- Measured on Debian (WSL) at `cad8bee`, SIGTERM 1 s after the ready line, four
  runs each: with an open pipe all four still ran after 12 s, and ended with 0
  within 0.2 s of one empty line; with `/dev/null` or a closed pipe all ended with
  0 in 0.1 to 0.2 s.
- Where it comes from, read from the code: `RunCommandsFrom` calls
  `Console.In.ReadLineAsync(token)` and only then waits for either the line or the
  stop. .NET reads `Console.In` synchronously even in its async methods, so the
  call does not return before there is a line, and the stop is never looked at.
- Who meets it: whatever starts MimirCLI and keeps the other end of its input -
  this suite does, a supervisor or `docker run -i` probably (not tested). systemd
  gives `/dev/null` unless told otherwise, and is not affected.
- It turned the CI (Debian) for `7236ee8` and every nightly from 2026-12-22 to
  2026-12-28 red, at `da4ebc7`: the gate's test kept the pipe open.
- Suggestion: read on a thread of its own (`Task.Run`), as the prompt does for its
  keys, or read lines from `Console.OpenStandardInput()` in a way the stop can
  leave behind.
- **Fixed** in MimirCLI `1aa24f4` with `Task.Run`. Measured on Debian (WSL) with an
  open, silent pipe: at once, 0.1 s and 1 s after the ready line, 15 of 15 ended with
  0. The test is in the gate, and the suite no longer ends the input first.

---

## Not yet explained

**On Windows, `ssh` hangs now and then at the end of a command line.** It is
`ssh.exe` that hangs: it has got everything from Mimir by then. Why it does is not
known.

- Tests: `CommandLineOverSshTests.NotAnAdmin_GetsNoCommandLine` and
  `SshRevocationTests.LeavingAdmins_EndsTheCommandLine`; since 2026-12-31 also
  `OpenSessionTests.AGrantTakenAway_CountsAtOnce`, whose administrator types at the
  command line. All stay in the gate.
- Seen three times on `windows-latest`: 2026-12-22 (`676087c`, MimirCLI `da4ebc7`)
  and twice on 2026-12-29 (`eb81f6e` and `ed06f6b`, MimirCLI `cad8bee`); and once
  on Windows 11 with every core busy (2026-12-29, MimirCLI `1aa24f4`).
- What it looks like: `ssh -tt` wrote nothing at all, not even the "Not permitted:
  ..." Mimir answers with, and did not end within one or two minutes. Nothing
  suggests that the login got a command line.
- Caught outside the suite with ssh's log, on the same busy machine (OpenSSH
  9.5p2): in the three logs that got past the sign-in, ssh had received everything
  (exit-status, EOF and CLOSE) and stopped at the same place, with its own output
  still to be written (`output open -> drain`, then nothing). These were ended
  after 25 s, so they may have been slow rather than stuck.
- Not seen again in a longer comparison on that machine: every connection that got
  past the sign-in - 45 refused by Mimir, 41 by OpenSSH's own server (10.0p2,
  `ForceCommand`) - ended with 1, with the line shown; 27 more came to nothing
  before that, for the load. Nor was it seen before, at `cad8bee`, in 188.
- Brought about on 2026-12-31 (Windows 11, OpenSSH 9.5p2), outside the suite: an
  administrator signs in, types `mount grant` and `quit`, with twelve such sessions
  at once. 7 of 456 hung for the 20 s they were given; at `1aa24f4` 2 of 151, so
  it is not new. With three at once: none of 400. In all six whose
  log was looked at, ssh had received exit-status, EOF and CLOSE and stopped at
  `output open -> drain`, with the last lines not shown; Mimir went on answering
  the others.
- Since 2026-12-29 a timeout in these tests says what each side was at: the end of
  ssh's log (`LogLevel=DEBUG3`), the TCP connections of the SSH port and Mimir's
  last lines (`OpenSsh.SshAsync`). ssh now logs more than it did when it hung, which
  may change the timing.
- Seen with that log on 2027-01-01, at `9266bd6`, in the gate on a busy machine
  (`NotAnAdmin_GetsNoCommandLine`), and at another place than before: ssh had sent
  its requests for a terminal and a shell and got no answer to them yet; the last
  line is `obfuscate_keystroke_timing: starting`. Mimir had let alice in; the
  connection stood. Which of the two was stuck this log does not say.
- It is not new: `CommandLineOverSshTests` nine times at each revision, six at once and
  eight cores busy, hung in this test once at `9266bd6` (the same last line) and once at
  `05f6c88` (its log could not be read). Outside the suite, without `-E` and with ssh's
  log on stderr, none of 883 sessions hung at `9266bd6` and none of 880 at `05f6c88`.
- At `043d620` and at `64fe889` it did not hang in the one full run there was of each (2027-01-01), which says little.
- To try next: the same with `ObscureKeystrokeTiming=no`, and what Mimir sends, on
  the wire. After a timeout `OpenSsh.SshAsync` cannot always read ssh's log, as the
  ended ssh still holds it; it then says "being used by another process" instead.

---

## Checked and in order

Worth recording because a server easily gets them wrong:

- An invisible mount cannot be told from a path that never was: for every
  operation (list, read, write, write below a file, delete, mkdir, move from,
  move onto) bob gets the same status and error for alice's `/private` as for a
  random name - `VirtualFileSystemTests.InvisibleMount_IsIndistinguishable_FromAPathThatNeverWas`.
- Dot segments, encoded or literal, with `/` or `\`, never lead out of a mount.
- A PUT broken off before its Content-Length leaves the old file, and creates
  no new one.
- The entity tag changes for content of the same length written within the
  same second.
- HSTS is sent over TLS on the frontend's responses, and never over plain
  HTTP (RFC 6797 §7.2: MUST NOT). Not on `/api` and `/dav`: §7.1 asks for it
  on each response over TLS with a SHOULD - "in order to accommodate various
  server- and network-side caches" -, and one response is enough for a
  browser to note the host (§8.1); a browser comes to the frontend first.
  testssl.sh reports it as "not offered" (LOW) for the API file it scans.
- REDbot finds nothing bad in the frontend, the JSON API, a download over the
  API and over WebDAV, a listing, a 401 and a 404: correct Content-Length;
  If-None-Match, If-Modified-Since and ranges for downloads; private or
  no-store for whatever a login sees; `nosniff` and a sandboxing CSP on every
  download. Its two warnings are not Mimir's: httplint calls `'unsafe-inline'`
  in a download's `style-src` "inline scripts" (the policy allows no script),
  and thinks `Cache-Control: public` on the frontend's bundle unnecessary.

- Over SFTP, with OpenSSH's sftp and scp: a grant or the right to write taken away
  counts at the next request of an open session, and for an upload that is on its
  way; a removed login loses its session in the middle of an upload; a lock taken
  over WebDAV meanwhile holds when the upload is closed. Each time the file stays
  as it was and nothing is left of the new one - as after a connection that broke
  off. A mount a login may not see answers all seven commands tried as a path that
  never was. `scp -O`, the old protocol, is refused.
- Over SFTP, with Midnight Commander: what else it shows as an error is right. For
  `/` it asks after each name, and for `/unavailable` the answer is `FAILURE`: mc
  says "SFTP Protocol Error 4 (-31)" and then lists the rest. A rename onto a name
  that is there, and a move into another mount, are refused; mc says so, then copies
  and removes by itself, and nothing is lost. OpenSSH's own server answers the
  rename in the same way (compared on 2026-12-30).
- Over SSH, signing in (2027-01-02): a one-time password is good in its slot of 30 seconds, the one before and the one
  after, and not two minutes off; the login's password and another login's one-time password are refused, with
  OpenSSH and with psftp. Wrong ones over SSH and wrong passwords over HTTP are counted together, per address, and the
  wait doubles; an address that waits gets no connection over SSH, another one does. Each guess is a line that the
  README's filter for fail2ban finds. A key that is not taken counts for nothing. Of three connections that have not
  signed in, a fourth from the same address is closed without a word.
- SFTP beside WebDAV (2027-01-02, `SftpAndWebDavTests`): the same bytes, sizes, times of change and names each way, and
  the same mounts and rights for every login. What is locked over WebDAV cannot be written, cut, dated, renamed,
  replaced or removed over SFTP, by the lock's own holder neither; a lock on a folder holds as the README says, to
  Depth 0 and to infinity, and a folder above a locked file stays where it is.
- mc cannot sign in with a one-time password, and that is mc's doing: it answers a
  keyboard-interactive prompt only where the prompt is "Password: ", and Mimir's is
  "One-time password: ". It sends an empty answer, which Mimir counts as a wrong
  one. OpenSSH's sftp got in with the same one-time password (measured by hand on
  Debian at `1aa24f4`, 2026-12-30; mc 4.8.33). With a key mc gets in.
- rclone's fstests, the suite rclone tests each of its backends with, run in alice's home: 98 pass,
  32 are skipped, none fails; over OpenSSH's sftp-server on the same machine, with rclone's default
  encoding, 93, 34 and none. rclone has to be told which characters a name cannot have
  (`--sftp-encoding`, the value is in `RcloneSftpFixture`); otherwise it is refused `:`, `?`, a
  trailing dot and the like, in words that say why.
- Over SFTP rclone finds no checksums to compare (it asks for `md5sum` in a shell, which nobody
  gets), so it sends a file again where only the time of change differs. `rclone check --download`
  compares the content.
- A move into another mount is refused over SFTP as over WebDAV, and rclone, psftp, WinSCP and mv
  over sshfs report it and do not copy. SFTP version 3 has no code for it, and OpenSSH's server answers a
  move between two disks with the same `FAILURE`. Nothing is lost.
- Mimir names no owner over SFTP. sshfs makes root of that, and git then refuses the repository
  ("dubious ownership"): mount with `-o uid=$(id -u),gid=$(id -g)`.
- Going on with an upload ("Reget" in mc, `reput` in sftp) takes Mimir far longer
  than an OpenSSH server: as a file is replaced in one step, Mimir first copies what
  is there. With 1 GiB there it took 35 s, with 2 GiB 67 s; OpenSSH's server under
  1 s, and `cp` of 2 GiB on the same disk 4 s. (Measured once, on a busy
  machine, Debian in WSL, at `1aa24f4`.) Nothing in the README says how long it may
  take, so this is no finding - but about 30 MB/s for a copy from disk to disk is slow.

## Open questions for the README

Both answered in Mimir's README at `c9ac9072`, and the tests now hold Mimir to
the answers:

- The shape of a listing: `{"path", "entry", "entries"}`, entries sorted by
  name, each with `name`, `path`, `type` (`file`, `directory`, `home`, `mount`,
  `virtual`), `modified`, `canWrite`, `canRemove`, a file's also `size` and
  `etag` - `VirtualFileSystemTests.Listing_HasTheDocumentedShape`.
- A move between mounts is `409 CrossMount`; removing or moving a mount point,
  `/home` or a directory of Mimir's own, or moving something onto one, is
  `403 AccessDenied`.
