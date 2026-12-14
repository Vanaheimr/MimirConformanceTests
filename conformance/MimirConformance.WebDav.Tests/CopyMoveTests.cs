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

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.WebDav.Tests
{

    /// <summary>
    /// COPY and MOVE (RFC 4918 §9.8, §9.9; Mimir README, "WebDAV"): "COPY goes
    /// anywhere, files keeping their time of change; MOVE within a mount or the
    /// private directory. A move into another answers 502 - RFC 4918's answer
    /// for another repository: the client copies and deletes, where it wants
    /// to." A Destination on another server, or outside /dav, is 502 too
    /// (RFC 4918 §9.9.4).
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    public sealed class CopyMoveTests(String TargetName) : WebDavTestBase(TargetName)
    {

        private Task<DavAnswer> Move(HttpClient Client, String From, String To, Boolean Collection = false, params (String, String)[] Headers)
            => Client.Dav("MOVE", MimirDav.Route(From, Collection), null, [ Destination(To, Collection), .. Headers ]);

        private Task<DavAnswer> Copy(HttpClient Client, String From, String To, Boolean Collection = false, params (String, String)[] Headers)
            => Client.Dav("COPY", MimirDav.Route(From, Collection), null, [ Destination(To, Collection), .. Headers ]);


        #region MOVE across mounts: 502

        [TestCase("/shared", "/home",        TestName = "{m}(from a mount into the private directory)")]
        [TestCase("/home",   "/shared",      TestName = "{m}(from the private directory into a mount)")]
        [TestCase("/shared", "/teams/sales", TestName = "{m}(from one mount into another)")]
        [Description("Mimir README: MOVE goes 'within a mount or the private directory. A move into another answers 502' (RFC 4918 §9.9.4) - and moves nothing: the file is where it was, and nothing is where it was to go.")]
        public async Task AMoveIntoAnotherMount_Is502_AndMovesNothing(String From, String To)
        {

            using var alice = Target.Basic(Alice);

            var name   = Unique("across");
            await Seed(alice, $"{From}/{name}");

            AssertError(await Move(alice, $"{From}/{name}", $"{To}/{name}"), 502, $"MOVE {From} -> {To}");

            Assert.That(await ContentOf(alice, $"{From}/{name}"), Is.EqualTo(Before), "the file is where it was");
            Assert.That(await ContentOf(alice, $"{To}/{name}"),   Is.Null,            "nothing is where it was to go");

        }

        [Test(Description = "Mimir README: a folder moved into another mount is 502 as a file is, and every file in it stays where it was.")]
        public async Task AFolderMovedIntoAnotherMount_Is502_AndMovesNothing()
        {

            using var alice = Target.Basic(Alice);

            var name = Unique("across-folder", "");
            await Collection(alice, "/shared/" + name);
            await Seed(alice, $"/shared/{name}/inner.txt");

            AssertError(await Move(alice, "/shared/" + name, "/home/" + name, Collection: true), 502, "MOVE of a folder into /home");

            Assert.That(await ContentOf(alice, $"/shared/{name}/inner.txt"), Is.EqualTo(Before));
            Assert.That(await Exists(alice, "/home/" + name, Collection: true), Is.False);

        }

        [Test(Description = "Mimir README: a move across mounts is refused before Overwrite is looked at - with Overwrite: T over a file in the other mount, that file stays as it was.")]
        public async Task AMoveAcrossMounts_LeavesWhatIsThere()
        {

            using var alice = Target.Basic(Alice);

            var name = Unique("across-over");
            await Seed(alice, "/shared/" + name, After);
            await Seed(alice, "/home/"   + name, Before);

            AssertError(await Move(alice, "/shared/" + name, "/home/" + name, false, ("Overwrite", "T")), 502, "MOVE over a file in /home");

            Assert.That(await ContentOf(alice, "/home/"   + name), Is.EqualTo(Before), "the file in /home is as it was");
            Assert.That(await ContentOf(alice, "/shared/" + name), Is.EqualTo(After),  "the file in /shared is as it was");

        }

        [Test(Description = "RFC 4918 §9.9.4: the client copies and deletes where it wants to - COPY into another mount is 201, and the file is in both places.")]
        public async Task WhatAMoveAcrossMountsRefuses_ACopyDoes()
        {

            using var alice = Target.Basic(Alice);

            var name = Unique("copy-across");
            await Seed(alice, "/shared/" + name);

            var answer = await Copy(alice, "/shared/" + name, "/home/" + name);

            Assert.That(answer.Code, Is.EqualTo(201), answer.ToString());
            Assert.That(await ContentOf(alice, "/home/"   + name), Is.EqualTo(Before));
            Assert.That(await ContentOf(alice, "/shared/" + name), Is.EqualTo(Before));

        }

        [Test(Description = "Mimir README: 'COPY goes anywhere, files keeping their time of change' - the copy in another mount has the original's DAV:getlastmodified.")]
        public async Task ACopy_KeepsTheTimeOfChange()
        {

            using var alice = Target.Basic(Alice);

            var name = Unique("copy-time");
            await Seed(alice, "/shared/" + name);

            var then = new DateTimeOffset(2001, 2, 3, 4, 5, 6, TimeSpan.Zero);
            var set  = await alice.PropPatch("/shared/" + name, new XElement(MimirDav.Microsoft + "Win32LastModifiedTime", then.ToString("r")));
            Assert.That(set.Code, Is.EqualTo(207), set.ToString());

            var answer = await Copy(alice, "/shared/" + name, "/home/" + name);
            Assert.That(answer.Code, Is.EqualTo(201), answer.ToString());

            Assert.That(await LastModifiedOf(alice, "/home/" + name), Is.EqualTo(then));

        }

        #endregion

        #region MOVE within a mount

        [Test(Description = "RFC 4918 §9.9.4: a MOVE within a mount to where nothing is answers 201, and the file is at its new place only.")]
        public async Task AMoveWithinAMount_Is201()
        {

            using var alice = Target.Basic(Alice);

            var from = "/shared/" + Unique("move-from");
            var to   = "/shared/" + Unique("move-to");
            await Seed(alice, from);

            var answer = await Move(alice, from, to);

            Assert.That(answer.Code, Is.EqualTo(201), answer.ToString());
            Assert.That(await ContentOf(alice, to),   Is.EqualTo(Before));
            Assert.That(await ContentOf(alice, from), Is.Null);

        }

        [Test(Description = "RFC 4918 §9.9.4: a MOVE within the private directory over a file that is there, with Overwrite: T, answers 204 and replaces it.")]
        public async Task AMoveOverAFile_Is204()
        {

            using var alice = Target.Basic(Alice);

            var from = "/home/" + Unique("move-over-from");
            var to   = "/home/" + Unique("move-over-to");
            await Seed(alice, from, After);
            await Seed(alice, to,   Before);

            var answer = await Move(alice, from, to, false, ("Overwrite", "T"));

            Assert.That(answer.Code, Is.EqualTo(204), answer.ToString());
            Assert.That(await ContentOf(alice, to),   Is.EqualTo(After));
            Assert.That(await ContentOf(alice, from), Is.Null);

        }

        [Test(Description = "RFC 4918 §10.6: Overwrite: F where something is answers 412, and moves nothing.")]
        public async Task OverwriteF_OverAFile_Is412()
        {

            using var alice = Target.Basic(Alice);

            var from = "/shared/" + Unique("no-overwrite-from");
            var to   = "/shared/" + Unique("no-overwrite-to");
            await Seed(alice, from, After);
            await Seed(alice, to,   Before);

            AssertError(await Move(alice, from, to, false, ("Overwrite", "F")), 412, "MOVE with Overwrite: F");

            Assert.That(await ContentOf(alice, to),   Is.EqualTo(Before));
            Assert.That(await ContentOf(alice, from), Is.EqualTo(After));

        }

        [Test(Description = "RFC 4918 §9.9.2: a MOVE of a collection moves everything below - Depth other than infinity is a bad request (400).")]
        public async Task AMove_WithDepth0_IsABadRequest()
        {

            using var alice = Target.Basic(Alice);

            var name = Unique("move-depth", "");
            await Collection(alice, "/shared/" + name);

            AssertError(await Move(alice, "/shared/" + name, "/shared/" + name + "-moved", true, ("Depth", "0")), 400, "MOVE with Depth: 0");

            Assert.That(await Exists(alice, "/shared/" + name, Collection: true), Is.True);

        }

        [Test(Description = "RFC 4918 §9.9.4: a resource is not its own destination - 403.")]
        public async Task AMoveOntoItself_Is403()
        {

            using var alice = Target.Basic(Alice);

            var file = "/shared/" + Unique("move-self");
            await Seed(alice, file);

            AssertError(await Move(alice, file, file), 403, "MOVE onto itself");
            Assert.That(await ContentOf(alice, file), Is.EqualTo(Before));

        }

        #endregion

        #region Destinations that are not here

        [Test(Description = "RFC 4918 §9.9.4: a Destination on another server is 502 - and nothing is moved.")]
        public async Task ADestinationOnAnotherServer_Is502()
        {

            using var alice = Target.Basic(Alice);

            var file = "/shared/" + Unique("elsewhere");
            await Seed(alice, file);

            var answer = await alice.Dav("MOVE", MimirDav.Route(file), null, ("Destination", "https://elsewhere.invalid" + MimirDav.Href(file + "-moved")));

            AssertError(answer, 502, "MOVE to another server");
            Assert.That(await ContentOf(alice, file), Is.EqualTo(Before));

        }

        [Test(Description = "Mimir: a Destination on this server outside /dav is not served over WebDAV here - 502, as another server's.")]
        public async Task ADestinationOutsideDav_Is502()
        {

            using var alice = Target.Basic(Alice);

            var file = "/shared/" + Unique("outside");
            await Seed(alice, file);

            var answer = await alice.Dav("COPY", MimirDav.Route(file), null, ("Destination", new Uri(Target.HttpBase, MimirApi.Files(file + "-copy")).AbsoluteUri));

            AssertError(answer, 502, "COPY to /api/v1/files");

        }

        [Test(Description = "RFC 4918 §9.8, §9.9: COPY and MOVE need a Destination - 400 without one.")]
        public async Task WithoutADestination_IsABadRequest()
        {

            using var alice = Target.Basic(Alice);

            var file = "/shared/" + Unique("no-destination");
            await Seed(alice, file);

            AssertError(await alice.Dav("MOVE", MimirDav.Route(file)), 400, "MOVE without Destination");
            AssertError(await alice.Dav("COPY", MimirDav.Route(file)), 400, "COPY without Destination");

        }

        [Test(Description = "RFC 4918 §10.3: a Destination may be an absolute path - a MOVE to /dav/... moves as the absolute URL does.")]
        public async Task ADestinationAsAPath_Moves()
        {

            using var alice = Target.Basic(Alice);

            var from = "/shared/" + Unique("path-from");
            var to   = "/shared/" + Unique("path-to");
            await Seed(alice, from);

            var answer = await alice.Dav("MOVE", MimirDav.Route(from), null, ("Destination", MimirDav.Href(to)));

            Assert.That(answer.Code, Is.EqualTo(201), answer.ToString());
            Assert.That(await ContentOf(alice, to), Is.EqualTo(Before));

        }

        #endregion

    }

}
