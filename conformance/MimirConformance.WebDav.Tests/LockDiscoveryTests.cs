/*
 * Copyright (c) 2010-2026 GraphDefined GmbH <achim.friedland@graphdefined.com>
 * This file is part of Vanaheimr Mimir Conformance Tests <https://www.github.com/Vanaheimr/MimirConformanceTests>
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

#region Usings

using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.WebDav.Tests
{

    /// <summary>
    /// Locks as WebDAV shows and keeps them (RFC 4918 §6, §9.10, §15.8; Mimir
    /// README, "Locks"): "lockdiscovery shows the lock to everybody, and its
    /// token only to its holder"; "a lock lasts what the client asks for, an
    /// hour at most, ten minutes where it does not say; a LOCK without a body
    /// and with the token in If refreshes it"; "a lock does not go along with
    /// what it is on: moved away or removed, it ends". alice and bob both may
    /// write /shared.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    public sealed class LockDiscoveryTests(String TargetName) : WebDavTestBase(TargetName)
    {

        private static readonly XNamespace DAV = MimirDav.DAV;

        [SetUp]
        public void RequireLocks()
            => Require(TargetFeatures.WebDav2);

        /// <summary>
        /// The DAV:activelock elements of a path, as the client's PROPFIND shows them.
        /// </summary>
        private static async Task<IReadOnlyList<XElement>> ActiveLocks(HttpClient Client, String VirtualPath, Boolean Collection = false)
        {

            var answer = await Client.PropFind(VirtualPath, Collection, "0", DAV + "lockdiscovery");

            Assert.That(answer.Code, Is.EqualTo(207), answer.ToString());

            var discovery = answer.Property(MimirDav.Href(VirtualPath, Collection), DAV + "lockdiscovery")
                                ?? throw new AssertionException("no DAV:lockdiscovery: " + answer);

            return [ .. discovery.Elements(DAV + "activelock") ];

        }

        private static String? TokenIn(XElement ActiveLock)
            => ActiveLock.Element(DAV + "locktoken")?.Element(DAV + "href")?.Value;

        private static Int64 SecondsIn(XElement ActiveLock)
        {
            var text = ActiveLock.Element(DAV + "timeout")!.Value;
            Assert.That(text, Does.StartWith("Second-"), "DAV:timeout as Second-n");
            return Int64.Parse(text["Second-".Length..]);
        }

        private static Task<DavAnswer> LockWith(HttpClient Client, String VirtualPath, String? Timeout, Boolean Shared = false, Boolean Collection = false, String Depth = "0")

            => Client.Dav("LOCK", MimirDav.Route(VirtualPath, Collection),
                          $"""
                          <?xml version="1.0" encoding="utf-8"?>
                          <D:lockinfo xmlns:D="DAV:">
                            <D:lockscope><D:{(Shared ? "shared" : "exclusive")}/></D:lockscope>
                            <D:locktype><D:write/></D:locktype>
                            <D:owner><D:href>mailto:someone@example.org</D:href></D:owner>
                          </D:lockinfo>
                          """,
                          [ ("Depth", Depth), .. Timeout is null ? Array.Empty<(String, String)>() : [ ("Timeout", Timeout) ] ]);


        #region lockdiscovery

        [Test(Description = "Mimir README: 'lockdiscovery shows the lock to everybody, and its token only to its holder' - bob, who took it, sees his token; alice sees the lock, its scope, depth, owner and root, and no token.")]
        public async Task LockDiscovery_ShowsTheTokenToItsHolderAlone()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var file  = "/shared/" + Unique("discovery");
            await Seed(bob, file);
            var token = await bob.Lock(file);

            var his   = (await ActiveLocks(bob, file)).Single();
            Assert.That(TokenIn(his), Is.EqualTo(token), "bob sees his token");

            var hers  = (await ActiveLocks(alice, file)).Single();
            Assert.That(hers.Element(DAV + "locktoken"), Is.Null, "alice sees no token: " + hers);
            Assert.That(hers.ToString(), Does.Not.Contain(token), "nor the token anywhere else");

            Assert.That(hers.Element(DAV + "locktype")?.Element(DAV + "write"),      Is.Not.Null, "DAV:locktype");
            Assert.That(hers.Element(DAV + "lockscope")?.Element(DAV + "exclusive"), Is.Not.Null, "DAV:lockscope");
            Assert.That(hers.Element(DAV + "depth")?.Value,                          Is.EqualTo("0"));
            Assert.That(hers.Element(DAV + "owner")?.Value,                          Is.EqualTo("mimir-conformance"));
            Assert.That(hers.Element(DAV + "lockroot")?.Element(DAV + "href")?.Value, Is.EqualTo(MimirDav.Href(file)));

        }

        [Test(Description = "RFC 4918 §9.10.1: the LOCK answer is the lock as DAV:lockdiscovery has it - with the token, for the login that took it, and the owner as given.")]
        public async Task TheLockAnswer_HasTheTokenAndTheOwner()
        {

            using var bob = Target.Basic(Bob);

            var file   = "/shared/" + Unique("lock-answer");
            await Seed(bob, file);

            var answer = await LockWith(bob, file, "Second-300");

            Assert.That(answer.Code, Is.EqualTo(200), answer.ToString());

            var token  = answer.Header("Lock-Token")!.Trim('<', '>');
            var active = answer.Xml.Root!.Element(DAV + "lockdiscovery")!.Element(DAV + "activelock")!;

            Assert.That(TokenIn(active), Is.EqualTo(token));
            Assert.That(active.Element(DAV + "owner")?.Element(DAV + "href")?.Value, Is.EqualTo("mailto:someone@example.org"), "the owner as XML, as given");

        }

        [Test(Description = "RFC 4918 §6.1, Mimir README: a lock of Depth infinity on a folder covers what is in it - lockdiscovery of a file in it shows the lock, with the folder as its DAV:lockroot.")]
        public async Task ADeepLock_ShowsOnWhatIsBelow_WithItsRoot()
        {

            using var bob = Target.Basic(Bob);

            var folder = "/shared/" + Unique("deep", "");
            await Collection(bob, folder);
            await Seed(bob, folder + "/inner.txt");
            var token  = await bob.Lock(folder, Collection: true, Depth: "infinity");

            var below  = (await ActiveLocks(bob, folder + "/inner.txt")).Single();

            Assert.That(TokenIn(below), Is.EqualTo(token));
            Assert.That(below.Element(DAV + "depth")?.Value, Is.EqualTo("infinity"));
            Assert.That(below.Element(DAV + "lockroot")?.Element(DAV + "href")?.Value, Is.EqualTo(MimirDav.Href(folder)).Or.EqualTo(MimirDav.Href(folder, true)));

        }

        [Test(Description = "RFC 4918 §9.11: after UNLOCK, lockdiscovery is empty.")]
        public async Task AfterUnlock_LockDiscoveryIsEmpty()
        {

            using var bob = Target.Basic(Bob);

            var file  = "/shared/" + Unique("unlocked");
            await Seed(bob, file);
            var token = await bob.Lock(file);

            Assert.That(await bob.Unlock(file, token), Is.EqualTo(System.Net.HttpStatusCode.NoContent));
            Assert.That(await ActiveLocks(bob, file), Is.Empty);

        }

        #endregion

        #region Timeouts

        [TestCase("Second-120",   120L, TestName = "{m}(what the client asks for)")]
        [TestCase(null,           600L, TestName = "{m}(ten minutes where it does not say)")]
        [TestCase("Second-86400", 3600L, TestName = "{m}(an hour at most)")]
        [TestCase("Infinite",     3600L, TestName = "{m}(Infinite is an hour)")]
        [TestCase("Infinite, Second-120", 3600L, TestName = "{m}(the first of the Timeout header)")]
        [Description("Mimir README: 'A lock lasts what the client asks for, an hour at most, ten minutes where it does not say' (RFC 4918 §10.7).")]
        public async Task ALock_LastsWhatItWasGiven(String? Timeout, Int64 Seconds)
        {

            using var bob = Target.Basic(Bob);

            var file   = "/shared/" + Unique("timeout");
            await Seed(bob, file);

            var answer = await LockWith(bob, file, Timeout);
            Assert.That(answer.Code, Is.EqualTo(200), answer.ToString());

            var left   = SecondsIn(answer.Xml.Root!.Element(DAV + "lockdiscovery")!.Element(DAV + "activelock")!);

            Assert.That(left, Is.InRange(Seconds - 5, Seconds));

        }

        [Test(Description = "Mimir README: 'a LOCK without a body and with the token in If refreshes it' (RFC 4918 §9.10.2) - 200, the timeout asked for, no new token.")]
        public async Task ALockWithoutABody_RefreshesTheLockOfTheIfHeader()
        {

            using var bob = Target.Basic(Bob);

            var file   = "/shared/" + Unique("refresh");
            await Seed(bob, file);
            var token  = await bob.Lock(file, Seconds: 60);

            var answer = await bob.Dav("LOCK", MimirDav.Route(file), null, ("If", $"(<{token}>)"), ("Timeout", "Second-1800"));

            Assert.That(answer.Code, Is.EqualTo(200), answer.ToString());
            Assert.That(answer.Header("Lock-Token"), Is.Null, "RFC 4918 §9.10.2: a refresh has no Lock-Token header");

            var active = answer.Xml.Root!.Element(DAV + "lockdiscovery")!.Element(DAV + "activelock")!;
            Assert.That(TokenIn(active),   Is.EqualTo(token));
            Assert.That(SecondsIn(active), Is.InRange(1795L, 1800L));

        }

        [Test(Description = "RFC 4918 §9.10.2: a LOCK without a body and without a token to refresh is 412 with DAV:lock-token-submitted.")]
        public async Task ALockWithoutABodyOrToken_Is412()
        {

            using var bob = Target.Basic(Bob);

            var file   = "/shared/" + Unique("refresh-nothing");
            await Seed(bob, file);
            await bob.Lock(file);

            var answer = await bob.Dav("LOCK", MimirDav.Route(file));

            AssertError(answer, 412, "LOCK without body and If");
            Assert.That(answer.Condition, Is.EqualTo(DAV + "lock-token-submitted"));

        }

        [Test(Description = "Mimir README: 'A token counts only for the login that took the lock' - alice cannot refresh bob's lock with his token (412).")]
        public async Task AnotherLogin_CannotRefreshTheLock()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var file  = "/shared/" + Unique("refresh-other");
            await Seed(bob, file);
            var token = await bob.Lock(file, Seconds: 60);

            var answer = await alice.Dav("LOCK", MimirDav.Route(file), null, ("If", $"(<{token}>)"), ("Timeout", "Second-1800"));

            Assert.That(answer.Code, Is.Not.EqualTo(200), answer.ToString());

            var left = SecondsIn((await ActiveLocks(bob, file)).Single());
            Assert.That(left, Is.LessThanOrEqualTo(60), "bob's lock was not refreshed");

        }

        #endregion

        #region Conflicts

        [Test(Description = "RFC 4918 §9.10.6: an exclusive lock where another login holds one is 423 with DAV:no-conflicting-lock.")]
        public async Task ALockOverAnExclusiveLock_Is423()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var file = "/shared/" + Unique("conflict");
            await Seed(bob, file);
            await bob.Lock(file);

            var answer = await LockWith(alice, file, "Second-60");

            AssertError(answer, 423, "alice's lock over bob's");
            Assert.That(answer.Condition, Is.EqualTo(DAV + "no-conflicting-lock"));

        }

        [Test(Description = "RFC 4918 §6.1: shared locks go together - alice and bob each hold one, each sees two in lockdiscovery and its own token alone; an exclusive one is 423.")]
        public async Task SharedLocks_GoTogether_ButNotWithAnExclusiveOne()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);
            using var carol = Target.Basic(Carol);

            var file = "/shared/" + Unique("shared");
            await Seed(bob, file);

            var his  = await bob.Lock(file, Shared: true);
            var hers = await alice.Lock(file, Shared: true);

            var bobSees = await ActiveLocks(bob, file);
            Assert.That(bobSees, Has.Count.EqualTo(2));
            Assert.That(bobSees.Select(TokenIn).OfType<String>(), Is.EqualTo(new[] { his }), "bob sees his own token alone");

            var aliceSees = await ActiveLocks(alice, file);
            Assert.That(aliceSees.Select(TokenIn).OfType<String>(), Is.EqualTo(new[] { hers }), "alice sees hers alone");

            AssertError(await LockWith(carol, file, "Second-60"), 423, "carol's exclusive lock over two shared ones");

        }

        [Test(Description = "RFC 4918 §9.10.3: a Depth infinity lock on a folder where a file in it is locked already is 423.")]
        public async Task ADeepLock_OverALockBelow_Is423()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var folder = "/shared/" + Unique("deep-conflict", "");
            await Collection(bob, folder);
            await Seed(bob, folder + "/inner.txt");
            await bob.Lock(folder + "/inner.txt");

            AssertError(await LockWith(alice, folder, "Second-60", Collection: true, Depth: "infinity"), 423, "a deep lock over a lock below");

        }

        #endregion

        #region What a lock is on

        [Test(Description = "RFC 4918 §9.10.4, Mimir README: 'A LOCK where nothing is makes an empty file' - 201, and a file of length 0.")]
        public async Task ALockWhereNothingIs_MakesAnEmptyFile()
        {

            using var bob = Target.Basic(Bob);

            var file   = "/shared/" + Unique("lock-null");

            var answer = await LockWith(bob, file, "Second-60");

            Assert.That(answer.Code, Is.EqualTo(201), answer.ToString());
            Assert.That(await ContentOf(bob, file), Is.Empty);

        }

        [Test(Description = "Mimir README: 'A lock does not go along with what it is on: moved away or removed, it ends' (RFC 4918 §7.7) - the moved file is not locked at its new place, and a new file at the old place is not either.")]
        public async Task AMovedFile_LeavesItsLockBehind()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var from  = "/shared/" + Unique("lock-moved-from");
            var to    = "/shared/" + Unique("lock-moved-to");
            await Seed(bob, from);
            var token = await bob.Lock(from);

            var moved = await bob.Dav("MOVE", MimirDav.Route(from), null, Destination(to), ("If", $"(<{token}>)"));
            Assert.That(moved.Code, Is.EqualTo(201), moved.ToString());

            Assert.That(await ActiveLocks(bob, to), Is.Empty, "no lock at the new place");
            Assert.That(await alice.DavPut(to,   After), Is.EqualTo(System.Net.HttpStatusCode.NoContent), "alice writes the moved file");
            Assert.That(await alice.DavPut(from, After), Is.EqualTo(System.Net.HttpStatusCode.Created),   "alice writes a new file at the old place");

        }

        [Test(Description = "Mimir README: a removed file's lock ends - a new file there is not locked.")]
        public async Task ARemovedFile_TakesItsLockAlong()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var file  = "/shared/" + Unique("lock-removed");
            await Seed(bob, file);
            var token = await bob.Lock(file);

            var removed = await bob.Dav("DELETE", MimirDav.Route(file), null, ("If", $"(<{token}>)"));
            Assert.That(removed.Code, Is.EqualTo(204), removed.ToString());

            Assert.That(await alice.DavPut(file, After), Is.EqualTo(System.Net.HttpStatusCode.Created), "a new file where the locked one was");
            Assert.That(await ActiveLocks(alice, file), Is.Empty);

        }

        [Test(Description = "RFC 4918 §9.11: UNLOCK with a token that is no lock of the resource is 409 with DAV:lock-token-matches-request-uri - and the lock holds on.")]
        public async Task UnlockWithAWrongToken_Is409()
        {

            using var bob = Target.Basic(Bob);

            var file   = "/shared/" + Unique("unlock-wrong");
            await Seed(bob, file);
            await bob.Lock(file);

            var answer = await bob.Dav("UNLOCK", MimirDav.Route(file), null, ("Lock-Token", "<urn:uuid:00000000-0000-0000-0000-000000000000>"));

            AssertError(answer, 409, "UNLOCK with a token of no lock");
            Assert.That(answer.Condition, Is.EqualTo(DAV + "lock-token-matches-request-uri"));
            Assert.That(await ActiveLocks(bob, file), Has.Count.EqualTo(1));

        }

        [Test(Description = "Mimir README: 'A token counts only for the login that took the lock' - alice cannot UNLOCK bob's lock with his token, and it holds on.")]
        public async Task AnotherLogin_CannotUnlock()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var file  = "/shared/" + Unique("unlock-other");
            await Seed(bob, file);
            var token = await bob.Lock(file);

            var answer = await alice.Dav("UNLOCK", MimirDav.Route(file), null, ("Lock-Token", $"<{token}>"));

            Assert.That(answer.Code, Is.Not.EqualTo(204), answer.ToString());
            Assert.That(await ActiveLocks(bob, file), Has.Count.EqualTo(1));
            Assert.That(await alice.DavPut(file, After, token), Is.EqualTo((System.Net.HttpStatusCode) 423), "and alice still cannot write it");

        }

        [Test(Description = "RFC 4918 §9.10.1: a lockinfo without a scope, or with a lock type other than write, is a bad request (400).")]
        public async Task ALockinfoWithoutScopeOrWrite_IsABadRequest()
        {

            using var bob = Target.Basic(Bob);

            var file = "/shared/" + Unique("lockinfo");
            await Seed(bob, file);

            AssertError(await bob.Dav("LOCK", MimirDav.Route(file),
                                      """<?xml version="1.0"?><D:lockinfo xmlns:D="DAV:"><D:locktype><D:write/></D:locktype></D:lockinfo>""",
                                      ("Depth", "0")),
                        400, "no lockscope");

            AssertError(await bob.Dav("LOCK", MimirDav.Route(file),
                                      """<?xml version="1.0"?><D:lockinfo xmlns:D="DAV:"><D:lockscope><D:exclusive/></D:lockscope><D:locktype><D:read/></D:locktype></D:lockinfo>""",
                                      ("Depth", "0")),
                        400, "a read lock");

            Assert.That(Encoding.UTF8.GetString(await ContentOf(bob, file) ?? []), Is.EqualTo(Encoding.UTF8.GetString(Before)));
            Assert.That(await ActiveLocks(bob, file), Is.Empty);

        }

        #endregion

    }

}
