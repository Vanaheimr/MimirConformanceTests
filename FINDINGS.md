# Findings

Deviations of Mimir from its specifications - its own README and the RFCs it
names or relies on - found by this suite. Each has a test that asserts what the
specification says; while the finding is open that test carries
`[Category("KnownIssue")]`, the CI gate leaves it out, and the nightly runs it as
a report.

Revision under test: MimirCLI `818028c` (Mimir `eb6741d`, Hermod `bc8ad0fd`, Styx `cefafd10`).
A-1 to A-4 were found at MimirCLI `2b9514c` and fixed in `c9ac9072`. litmus against
`/dav` and the lock tests of the API found nothing at `818028c`.

| ID | Area | Severity | State |
|----|------|----------|-------|
| [A-1](#a-1) | HTTP API: 401 without a challenge for browsers | spec (MUST) | fixed in `c9ac9072` |
| [A-2](#a-2) | HTTP API: If-Unmodified-Since ignored on PUT | spec (MUST), lost updates | fixed in `c9ac9072` |
| [A-3](#a-3) | HTTP API: some path refusals answer in plain text, not the JSON error | README | fixed in `c9ac9072` |
| [A-4](#a-4) | HTTP API: error messages name the path inside the mount | README, cosmetic | fixed in `c9ac9072` |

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
- HSTS is sent over TLS on the frontend's responses (not on `/api`, which RFC
  6797 does not require), and never over plain HTTP.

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
