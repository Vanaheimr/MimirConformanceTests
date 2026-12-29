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

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// The SSH keys of a target, made with ssh-keygen: one for every login of
    /// the scenario, authorized in an OpenSSH authorized_keys file of the
    /// login's own (Mimir README, "SSH"), a second one for the administrator -
    /// to take away while the first stays - and one the server is never told
    /// about.
    /// </summary>
    public sealed class TargetSshKeys
    {

        #region Data

        private readonly String                 directory;
        private readonly IReadOnlySet<String>   logins;

        #endregion

        #region Properties

        /// <summary>A known_hosts file of the target's own.</summary>
        public String  KnownHostsFile  => Path.Combine(directory, "known_hosts");

        /// <summary>A key the server does not know.</summary>
        public String  UnknownKeyFile  => Path.Combine(directory, "unknown");

        #endregion

        #region Constructor(s)

        private TargetSshKeys(String Directory, IReadOnlySet<String> Logins)
        {
            this.directory  = Directory;
            this.logins     = Logins;
        }

        #endregion


        #region (static) CreateAsync(Directory, AuthorizedKeysDirectory, Logins)

        /// <summary>
        /// Make the keys in one directory, and authorize them in the other.
        /// </summary>
        public static async Task<TargetSshKeys> CreateAsync(String                      Directory,
                                                            String                      AuthorizedKeysDirectory,
                                                            IEnumerable<ScenarioLogin>  Logins)
        {

            System.IO.Directory.CreateDirectory(Directory);
            System.IO.Directory.CreateDirectory(AuthorizedKeysDirectory);

            var names = Logins.Select(login => login.Login).ToHashSet(StringComparer.Ordinal);

            await Task.WhenAll([ .. names.Select(Authorize),
                                 OpenSsh.GenerateKeyAsync(Path.Combine(Directory, "unknown"), "nobody@mimir-conformance") ]);

            return new TargetSshKeys(Directory, names);

            async Task Authorize(String Login)
            {

                var publicKeys = new List<String> { await OpenSsh.GenerateKeyAsync(Path.Combine(Directory, Login), Login + "@mimir-conformance") };

                if (Login == Scenario.Admin.Login)
                    publicKeys.Add(await OpenSsh.GenerateKeyAsync(Path.Combine(Directory, Login + "-2"), Login + "-laptop@mimir-conformance"));

                await File.WriteAllTextAsync(Path.Combine(AuthorizedKeysDirectory, Login), String.Join("\n", publicKeys) + "\n");

            }

        }

        #endregion

        #region KeyFileOf(Login), SecondKeyFileOf(Login)

        public String? KeyFileOf(String Login)

            => logins.Contains(Login)
                   ? Path.Combine(directory, Login)
                   : null;

        public String? SecondKeyFileOf(String Login)

            => Login == Scenario.Admin.Login && logins.Contains(Login)
                   ? Path.Combine(directory, Login + "-2")
                   : null;

        #endregion

    }

}
