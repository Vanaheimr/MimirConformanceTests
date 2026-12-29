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

using System.Security.Cryptography.X509Certificates;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// The targets a run uses. MIMIR_TARGETS names them, separated by commas;
    /// without it every Mimir target runs. Reference servers join here as they
    /// are added (PLAN.md §4.2).
    /// </summary>
    public static class MimirTargets
    {

        public const String InProcess     = "mimir-inproc";
        public const String InProcessTls  = "mimir-inproc-tls";
        public const String Cli           = "mimir-cli";

        private static readonly String[] all = [ InProcess, InProcessTls, Cli ];

        /// <summary>
        /// The selected targets that serve MimirCLI's command line over SSH.
        /// </summary>
        public static IEnumerable<String> WithSsh
            => Selected.Where(name => name == Cli);

        /// <summary>
        /// The selected targets that serve WebDAV below /dav (Mimir phase 7).
        /// </summary>
        public static IEnumerable<String> WithWebDav
            => Selected;

        /// <summary>
        /// The selected targets that serve SFTP (Mimir phase 8), once each: the
        /// TLS of the HTTP port changes nothing here.
        /// </summary>
        public static IEnumerable<String> WithSftp
            => Selected.Where(name => name is InProcess or Cli);

        /// <summary>
        /// The selected targets that speak HTTPS - the ones a TLS scanner has
        /// something to look at.
        /// </summary>
        public static IEnumerable<String> WithTls
            => Selected.Where(name => name is InProcessTls or Cli);

        /// <summary>
        /// The selected targets that are the MimirCLI program.
        /// </summary>
        public static IEnumerable<String> Programs
            => Selected.Where(name => name == Cli);

        /// <summary>
        /// The names of the targets this run uses - the source of every
        /// [TestFixtureSource] in the suite.
        /// </summary>
        public static IEnumerable<String> Selected
        {
            get
            {

                var wanted = Environment.GetEnvironmentVariable("MIMIR_TARGETS");

                if (String.IsNullOrWhiteSpace(wanted))
                    return all;

                return wanted.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).
                              Where (name => all.Contains(name)).
                              ToArray();

            }
        }

        /// <summary>
        /// Start one target, seeded with the scenario - on the loopback, or on
        /// the one IPv4 address given, for clients elsewhere. Over TLS with a
        /// certificate made for this run, or with the one given (it stays the
        /// caller's; the mimir-cli target needs its key exportable). With SSH
        /// where asked - mimir-cli always has it.
        /// </summary>
        public static async Task<IMimirTarget> Start(String             Name,
                                                     Scenario?          World          = null,
                                                     String?            ListenAddress  = null,
                                                     X509Certificate2?  Certificate    = null,
                                                     Boolean            WithSsh        = false)

            => Name switch {
                   InProcess     => await MimirInProcessTarget.Start(Name, TLS: false, World ?? Scenario.Standard, ListenAddress, WithSsh: WithSsh),
                   InProcessTls  => await MimirInProcessTarget.Start(Name, TLS: true,  World ?? Scenario.Standard, ListenAddress, Certificate, WithSsh),
                   Cli           => await MimirCliTarget.      Start(Name,             World ?? Scenario.Standard, ListenAddress, Certificate),
                   _             => throw new ArgumentException($"Unknown target '{Name}'.", nameof(Name))
               };

    }

}
