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
    /// The If header beyond a single token (RFC 4918 §10.4; Mimir README,
    /// "Locks": "checked as a precondition - tagged and untagged lists, lock
    /// tokens, entity tags, Not - and gives the tokens along"). A list holds
    /// where all its conditions do; the header holds where, for each resource
    /// it names, one of its lists holds. Where it does not: 412.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    public sealed class IfHeaderTests(String TargetName) : WebDavTestBase(TargetName)
    {

        private const String Stranger = "urn:uuid:00000000-0000-0000-0000-000000000000";
        private const String StaleTag = "\"0-0\"";

        private static Task<DavAnswer> Put(HttpClient Client, String VirtualPath, String? If, Byte[]? Content = null)

            => Client.Dav("PUT", MimirDav.Route(VirtualPath), Encoding.UTF8.GetString(Content ?? After),
                          If is null ? [] : [ ("If", If) ]);

        private async Task AssertUnchanged(HttpClient Client, String VirtualPath)
            => Assert.That(await ContentOf(Client, VirtualPath), Is.EqualTo(Before), "the file is as it was");

        private async Task AssertChanged(HttpClient Client, String VirtualPath)
            => Assert.That(await ContentOf(Client, VirtualPath), Is.EqualTo(After), "the file was written");


        #region Untagged lists

        [Test(Description = "RFC 4918 §10.4.2: the lists of an If header are alternatives - one that holds is enough. A wrong token in the first list, the lock's in the second: written.")]
        public async Task OfTwoLists_OneHolding_IsEnough()
        {

            Require(TargetFeatures.WebDav2);
            using var alice = Target.Basic(Alice);

            var file  = "/shared/" + Unique("if-or");
            await Seed(alice, file);
            var token = await alice.Lock(file);

            var answer = await Put(alice, file, $"(<{Stranger}>) (<{token}>)");

            Assert.That(answer.Code, Is.EqualTo(204), answer.ToString());
            await AssertChanged(alice, file);

        }

        [Test(Description = "RFC 4918 §10.4.2: the conditions of one list all have to hold. The lock's token with an entity tag the file does not have: 412, and nothing written.")]
        public async Task TheConditionsOfAList_AllHaveToHold()
        {

            Require(TargetFeatures.WebDav2);
            using var alice = Target.Basic(Alice);

            var file  = "/shared/" + Unique("if-and");
            await Seed(alice, file);
            var token = await alice.Lock(file);

            var answer = await Put(alice, file, $"(<{token}> [{StaleTag}])");

            AssertError(answer, 412, "a token that holds and an entity tag that does not");
            await AssertUnchanged(alice, file);

        }

        [Test(Description = "RFC 4918 §10.4.2: the lock's token together with the file's entity tag hold, and the write goes through.")]
        public async Task TheTokenWithTheCurrentETag_Holds()
        {

            Require(TargetFeatures.WebDav2);
            using var alice = Target.Basic(Alice);

            var file  = "/shared/" + Unique("if-token-etag");
            await Seed(alice, file);
            var etag  = await ETagOf(alice, file);
            var token = await alice.Lock(file);

            var answer = await Put(alice, file, $"(<{token}> [{etag}])");

            Assert.That(answer.Code, Is.EqualTo(204), answer.ToString());
            await AssertChanged(alice, file);

        }

        [Test(Description = "RFC 4918 §10.4.8: an entity tag in an If header is a precondition without any lock - the current one holds, a stale one is 412 and writes nothing.")]
        public async Task AnETag_IsAPrecondition_WithoutALock()
        {

            using var alice = Target.Basic(Alice);

            var file = "/shared/" + Unique("if-etag");
            await Seed(alice, file);
            var etag = await ETagOf(alice, file);

            AssertError(await Put(alice, file, $"([{StaleTag}])"), 412, "a stale entity tag");
            await AssertUnchanged(alice, file);

            var answer = await Put(alice, file, $"([{etag}])");
            Assert.That(answer.Code, Is.EqualTo(204), "the current entity tag: " + answer);
            await AssertChanged(alice, file);

        }

        [Test(Description = "RFC 4918 §10.4.5: Not turns a condition round - 'Not' with the file's own entity tag does not hold (412), 'Not' with a stale one does.")]
        public async Task Not_TurnsAnETagRound()
        {

            using var alice = Target.Basic(Alice);

            var file = "/shared/" + Unique("if-not-etag");
            await Seed(alice, file);
            var etag = await ETagOf(alice, file);

            AssertError(await Put(alice, file, $"(Not [{etag}])"), 412, "Not of the current entity tag");
            await AssertUnchanged(alice, file);

            var answer = await Put(alice, file, $"(Not [{StaleTag}])");
            Assert.That(answer.Code, Is.EqualTo(204), "Not of a stale entity tag: " + answer);

        }

        [Test(Description = "RFC 4918 §10.4.8: DAV:no-lock is the state token no lock ever has - (<DAV:no-lock>) never holds, (Not <DAV:no-lock>) always does.")]
        public async Task NoLock_NeverHolds_AndItsNotAlways()
        {

            using var alice = Target.Basic(Alice);

            var file = "/shared/" + Unique("if-no-lock");
            await Seed(alice, file);

            AssertError(await Put(alice, file, "(<DAV:no-lock>)"), 412, "(<DAV:no-lock>)");
            await AssertUnchanged(alice, file);

            var answer = await Put(alice, file, "(Not <DAV:no-lock>)");
            Assert.That(answer.Code, Is.EqualTo(204), "(Not <DAV:no-lock>): " + answer);

        }

        [Test(Description = "RFC 4918 §10.4.1: a token that is no lock of the resource does not hold - 412, even where nothing is locked.")]
        public async Task AStrangersToken_DoesNotHold()
        {

            using var alice = Target.Basic(Alice);

            var file = "/shared/" + Unique("if-stranger");
            await Seed(alice, file);

            AssertError(await Put(alice, file, $"(<{Stranger}>)"), 412, "a token of no lock");
            await AssertUnchanged(alice, file);

        }

        [Test(Description = "Mimir README, Locks: the If header 'gives the tokens along' - untagged, the token of a Depth infinity lock on a folder lets a new file in it be made (RFC 4918 §7.5); without it the folder is locked (423).")]
        public async Task AFoldersToken_GoesAlong_ForANewFileInIt()
        {

            Require(TargetFeatures.WebDav2);
            using var alice = Target.Basic(Alice);

            var folder = "/shared/" + Unique("if-folder", "");
            await Collection(alice, folder);
            var token  = await alice.Lock(folder, Collection: true, Depth: "infinity");

            var without = await Put(alice, folder + "/new-without.txt", null, Before);
            Assert.That(without.Code, Is.EqualTo(423), "a new file in the locked folder without its token: " + without);

            var with = await Put(alice, folder + "/new-with.txt", $"(<{token}>)", Before);
            Assert.That(with.Code, Is.EqualTo(201), "the same with the folder's token: " + with);

        }

        #endregion

        #region Tagged lists

        [Test(Description = "RFC 4918 §10.4.6: a tagged list names its resource - the request's own, as an absolute URL, holds with the lock's token.")]
        public async Task ATaggedList_OfTheRequestsResource_Holds()
        {

            Require(TargetFeatures.WebDav2);
            using var alice = Target.Basic(Alice);

            var file  = "/shared/" + Unique("if-tagged");
            await Seed(alice, file);
            var token = await alice.Lock(file);

            var answer = await Put(alice, file, $"<{Target.Url(file)}> (<{token}>)");

            Assert.That(answer.Code, Is.EqualTo(204), answer.ToString());
            await AssertChanged(alice, file);

        }

        [Test(Description = "RFC 4918 §10.4 (Simple-ref): a resource tag may be a path alone - </dav/...> holds as the absolute URL does.")]
        public async Task ATaggedList_WithAPathAlone_Holds()
        {

            Require(TargetFeatures.WebDav2);
            using var alice = Target.Basic(Alice);

            var file  = "/shared/" + Unique("if-tagged-path");
            await Seed(alice, file);
            var token = await alice.Lock(file);

            var answer = await Put(alice, file, $"<{MimirDav.Href(file)}> (<{token}>)");

            Assert.That(answer.Code, Is.EqualTo(204), answer.ToString());

        }

        [Test(Description = "RFC 4918 §10.4.6: a tagged list of another resource is checked against that resource - the folder's lock, named with the folder, lets a new file in it be made; a stranger's token for the folder is 412.")]
        public async Task ATaggedList_OfAnotherResource_IsCheckedThere()
        {

            Require(TargetFeatures.WebDav2);
            using var alice = Target.Basic(Alice);

            var folder = "/shared/" + Unique("if-tagged-folder", "");
            await Collection(alice, folder);
            var token  = await alice.Lock(folder, Collection: true, Depth: "infinity");

            var wrong = await Put(alice, folder + "/a.txt", $"<{Target.Url(folder, Collection: true)}> (<{Stranger}>)", Before);
            AssertError(wrong, 412, "a stranger's token, tagged with the folder");

            var right = await Put(alice, folder + "/a.txt", $"<{Target.Url(folder, Collection: true)}> (<{token}>)", Before);
            Assert.That(right.Code, Is.EqualTo(201), "the folder's token, tagged with the folder: " + right);

        }

        [Test(Description = "RFC 4918 §10.4.6: with tagged lists, every resource named has to hold - one that holds and one that does not are 412.")]
        public async Task TaggedLists_EveryResourceHasToHold()
        {

            using var alice = Target.Basic(Alice);

            var first  = "/shared/" + Unique("if-two-a");
            var second = "/shared/" + Unique("if-two-b");
            await Seed(alice, first);
            await Seed(alice, second);

            var etag   = await ETagOf(alice, first);

            var answer = await Put(alice, first, $"<{Target.Url(first)}> ([{etag}]) <{Target.Url(second)}> ([{StaleTag}])");

            AssertError(answer, 412, "the second resource's list does not hold");
            await AssertUnchanged(alice, first);

        }

        [Test(Description = "Mimir: a resource tag of another server is no resource here - the If header does not hold (412).")]
        public async Task ATaggedList_OfAnotherServer_DoesNotHold()
        {

            using var alice = Target.Basic(Alice);

            var file = "/shared/" + Unique("if-elsewhere");
            await Seed(alice, file);

            var answer = await Put(alice, file, $"<https://elsewhere.invalid{MimirDav.Href(file)}> (Not <DAV:no-lock>)");

            AssertError(answer, 412, "a resource tag of another server");
            await AssertUnchanged(alice, file);

        }

        #endregion

        #region Not an If header

        [TestCase("<urn:uuid:00000000-0000-0000-0000-000000000000>",                       TestName = "{m}(a token without a list)")]
        [TestCase("(<urn:uuid:00000000-0000-0000-0000-000000000000>",                      TestName = "{m}(a list that does not end)")]
        [TestCase("()",                                                                    TestName = "{m}(an empty list)")]
        [TestCase("(Not)",                                                                 TestName = "{m}(Not without a condition)")]
        [TestCase("(Not <DAV:no-lock>) x",                                                 TestName = "{m}(something after the lists)")]
        [TestCase("(Not <DAV:no-lock>) </dav/shared/x> (Not <DAV:no-lock>)",               TestName = "{m}(untagged and tagged lists together)")]
        [Description("RFC 4918 §10.4: what is no If header is a bad request (400), and writes nothing.")]
        public async Task WhatIsNoIfHeader_IsABadRequest(String If)
        {

            using var alice = Target.Basic(Alice);

            var file = "/shared/" + Unique("if-malformed");
            await Seed(alice, file);

            AssertError(await Put(alice, file, If), 400, $"If: {If}");
            await AssertUnchanged(alice, file);

        }

        #endregion

    }

}
