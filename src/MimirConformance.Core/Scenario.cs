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

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// What a principal may do with a mount: Mimir's "r", "rw" and "none".
    /// </summary>
    public enum ScenarioAccess
    {
        None,
        Read,
        Write
    }

    /// <summary>
    /// A login of the scenario.
    /// </summary>
    public sealed record ScenarioLogin(String                 Login,
                                       String                 Password,
                                       IReadOnlyList<String>  Groups);

    /// <summary>
    /// A grant on a mount: a login, "@group" or "*".
    /// </summary>
    public sealed record ScenarioGrant(String          Principal,
                                       ScenarioAccess  Access);

    /// <summary>
    /// A mount of the scenario. A <paramref name="Missing"/> mount names a
    /// directory that is deliberately not there - a disk not mounted.
    /// </summary>
    public sealed record ScenarioMount(String                        Path,
                                       IReadOnlyList<ScenarioGrant>  Grants,
                                       Boolean                       Missing = false);

    /// <summary>
    /// A file of the scenario: below a mount by its virtual path, or - with
    /// <paramref name="HomeOf"/> - in that login's private directory, by its
    /// path relative to /home.
    /// </summary>
    public sealed record ScenarioFile(String   Path,
                                      Byte[]   Content,
                                      String?  HomeOf = null);


    /// <summary>
    /// The one world every target is seeded with (PLAN.md §4.3).
    /// </summary>
    /// <remarks>
    /// <code>
    /// alice (@family)  bob (@family)  carol
    ///
    /// /shared        *        rw
    /// /readonly      *        r
    /// /teams/sales   alice rw, @family r
    /// /private       alice    rw          invisible to bob and carol
    /// /unavailable   *        rw          its directory is missing
    /// </code>
    /// </remarks>
    public sealed class Scenario
    {

        #region Logins

        public static readonly ScenarioLogin Alice = new ("alice", "alice-correct-horse-battery", [ "family" ]);
        public static readonly ScenarioLogin Bob   = new ("bob",   "bob-staple-of-the-month",     [ "family" ]);
        public static readonly ScenarioLogin Carol = new ("carol", "carol-no-grants-at-all",      [ ]);

        /// <summary>
        /// The administrator: in the group MimirCLI gives its command line over
        /// SSH to. No grant names it, so in the file system it is a login like carol.
        /// </summary>
        public static readonly ScenarioLogin Admin = new ("admin", "admin-keeps-the-keys",        [ "admins" ]);

        #endregion

        #region Contents

        /// <summary>A short text, the same everywhere.</summary>
        public static readonly Byte[] SmallText   = Encoding.UTF8.GetBytes("Hello, Mimir!\n");

        /// <summary>64 KiB of a pattern that does not repeat on a power of two, for ranges.</summary>
        public static readonly Byte[] Numbers     = [ .. Enumerable.Range(0, 65536).Select(i => (Byte) (i % 251)) ];

        /// <summary>A page that would run a script if a browser rendered it.</summary>
        public static readonly Byte[] ActiveHtml  = Encoding.UTF8.GetBytes("<!DOCTYPE html><html><body><script>document.title='pwned'</script></body></html>\n");

        /// <summary>An SVG picture that carries a script - a picture that is not inert.</summary>
        public static readonly Byte[] ActiveSvg   = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1\" height=\"1\"><script>alert(1)</script></svg>\n");

        /// <summary>The smallest valid PNG: one transparent pixel.</summary>
        public static readonly Byte[] TinyPng     = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

        #endregion


        #region Properties

        public IReadOnlyList<ScenarioLogin>  Logins  { get; }
        public IReadOnlyList<ScenarioMount>  Mounts  { get; }
        public IReadOnlyList<ScenarioFile>   Files   { get; }

        #endregion

        #region Constructor(s)

        public Scenario(IReadOnlyList<ScenarioLogin>  Logins,
                        IReadOnlyList<ScenarioMount>  Mounts,
                        IReadOnlyList<ScenarioFile>   Files)
        {
            this.Logins  = Logins;
            this.Mounts  = Mounts;
            this.Files   = Files;
        }

        #endregion


        #region Standard

        /// <summary>
        /// The scenario of PLAN.md §4.3.
        /// </summary>
        public static Scenario Standard { get; } = new (

            [ Alice, Bob, Carol, Admin ],

            [
                new ("/shared",       [ new ("*",       ScenarioAccess.Write) ]),
                new ("/readonly",     [ new ("*",       ScenarioAccess.Read)  ]),
                new ("/teams/sales",  [ new ("alice",   ScenarioAccess.Write),
                                        new ("@family", ScenarioAccess.Read)  ]),
                new ("/private",      [ new ("alice",   ScenarioAccess.Write) ]),
                new ("/unavailable",  [ new ("*",       ScenarioAccess.Write) ], Missing: true)
            ],

            [
                new ("/shared/small.txt",       SmallText),
                new ("/shared/numbers.bin",     Numbers),
                new ("/shared/empty.txt",       [ ]),
                new ("/shared/page.html",       ActiveHtml),
                new ("/shared/drawing.svg",     ActiveSvg),
                new ("/shared/pixel.png",       TinyPng),
                new ("/shared/ärger.txt",  SmallText),                    // "ärger.txt", NFC
                new ("/shared/folder/inner.txt", SmallText),
                new ("/readonly/readme.txt",    SmallText),
                new ("/teams/sales/q4.txt",     SmallText),
                new ("/private/secret.txt",     SmallText),
                new ("notes.txt",               SmallText, HomeOf: "alice")
            ]

        );

        #endregion


        #region VisibleRoot(Login)

        /// <summary>
        /// The names a login must see in "/" (Mimir README: "/" shows home and
        /// every mount the login may read; a mount it may not read is not there,
        /// not even as a name).
        /// </summary>
        public IReadOnlyList<String> VisibleRoot(ScenarioLogin Login)
        {

            var names = new SortedSet<String>(StringComparer.Ordinal) { "home" };

            foreach (var mount in Mounts)
                if (MayRead(Login, mount))
                    names.Add(mount.Path.Split('/', StringSplitOptions.RemoveEmptyEntries)[0]);

            return [ .. names ];

        }

        #endregion

        #region MayRead(Login, Mount) / MayWrite(Login, Mount)

        public static ScenarioAccess AccessOf(ScenarioLogin Login, ScenarioMount Mount)
        {

            var access = ScenarioAccess.None;

            foreach (var grant in Mount.Grants)
            {

                var applies = grant.Principal == "*"
                           || grant.Principal == Login.Login
                           || (grant.Principal.StartsWith('@') && Login.Groups.Contains(grant.Principal[1..]));

                if (applies && grant.Access > access)
                    access = grant.Access;

            }

            return access;

        }

        public static Boolean MayRead (ScenarioLogin Login, ScenarioMount Mount)
            => AccessOf(Login, Mount) >= ScenarioAccess.Read;

        public static Boolean MayWrite(ScenarioLogin Login, ScenarioMount Mount)
            => AccessOf(Login, Mount) >= ScenarioAccess.Write;

        #endregion

    }

}
