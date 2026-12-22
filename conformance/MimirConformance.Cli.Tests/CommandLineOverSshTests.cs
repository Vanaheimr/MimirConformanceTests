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

using System.Text.RegularExpressions;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.Cli.Tests
{

    /// <summary>
    /// MimirCLI's command line over SSH (Mimir phase 5, MimirCLI README and
    /// PLAN.md L5), driven with the OpenSSH client of this machine: the
    /// command line for a login of @admins with a key, and nothing for anybody
    /// else - no exec, no real shell, no forwarding, no password.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithSsh))]
    public sealed partial class CommandLineOverSshTests(String TargetName)
    {

        private IMimirSshTarget Target = null!;

        [OneTimeSetUp]
        public async Task StartTarget()
            => Target = (IMimirSshTarget) await MimirTargets.Start(TargetName);

        [OneTimeTearDown]
        public async Task StopTarget()
        {
            if (Target is not null)
                await Target.DisposeAsync();
        }


        private Task<(Int32 ExitCode, String StdOut, String StdErr)> Ssh(String               Login,
                                                                         String?              KeyFile,
                                                                         IEnumerable<String>  More,
                                                                         String?              Input = null)

            => OpenSsh.RunAsync(OpenSsh.Ssh,
                                [ .. OpenSsh.Arguments(Target.SshPort, Login, KeyFile, Target.KnownHostsFile), .. More ],
                                Input,
                                TimeSpan.FromSeconds(60));

        private const String SignedIn = "signed in as '";


        [Test(Description = "MimirCLI README: the logins of @admins get the command line over SSH, with a key - 'ssh -p <port> <login>@<host>', a terminal and all.")]
        public async Task Admin_WithKey_GetsTheCommandLine()
        {

            var (exitCode, stdout, stderr) = await Ssh(Scenario.Admin.Login, Target.KeyFileOf(Scenario.Admin.Login), [ "-tt", "127.0.0.1" ], "quit\r");

            var screen = OpenSsh.WithoutEscapes(stdout);

            Assert.That(screen,   Does.Contain(SignedIn + Scenario.Admin.Login + "'"), stderr);
            Assert.That(exitCode, Is.Zero, "'quit' leaves with 0\n" + screen + stderr);

        }

        [Test(Description = "MimirCLI: the command line wants a terminal - without one (ssh -T) it says so and ends, rather than reading keys from nowhere.")]
        public async Task CommandLine_WithoutATerminal_SaysSoAndEnds()
        {

            var (exitCode, stdout, stderr) = await Ssh(Scenario.Admin.Login, Target.KeyFileOf(Scenario.Admin.Login), [ "-T", "127.0.0.1" ]);

            Assert.That(OpenSsh.WithoutEscapes(stdout), Does.Contain("wants a terminal"), stderr);
            Assert.That(exitCode,                       Is.Not.Zero);

        }

        [Test(Description = "Mimir phase 5: a login that is not in @admins gets no command line, even with a key the server accepts.")]
        public async Task NotAnAdmin_GetsNoCommandLine()
        {

            var (exitCode, stdout, stderr) = await Ssh(Scenario.Alice.Login, Target.KeyFileOf(Scenario.Alice.Login), [ "-tt", "127.0.0.1" ], "quit\r");

            Assert.That(OpenSsh.WithoutEscapes(stdout), Does.Not.Contain(SignedIn), stderr);
            Assert.That(exitCode,                       Is.Not.Zero);

        }

        [TestCase("who",                      TestName = "{m}(a command of the command line)")]
        [TestCase("echo SHELL:; /bin/sh",     TestName = "{m}(mc's shell link)")]
        [TestCase("scp -t /shared",           TestName = "{m}(legacy scp)")]
        [TestCase("sh -c id",                 TestName = "{m}(a shell)")]
        [Description("PLAN.md L5 and Mimir phase 5: never an exec that runs a command - not even for an admin, not even a command of Mimir's own command line.")]
        public async Task Exec_IsRefused_EvenForAnAdmin(String Command)
        {

            var (exitCode, stdout, stderr) = await Ssh(Scenario.Admin.Login, Target.KeyFileOf(Scenario.Admin.Login), [ "-T", "127.0.0.1", Command ]);

            Assert.That(exitCode,                       Is.Not.Zero, stdout + stderr);
            Assert.That(OpenSsh.WithoutEscapes(stdout), Does.Not.Contain(SignedIn));
            Assert.That(stdout,                         Does.Not.Contain("uid="), "no command ran");

        }

        [GeneratedRegex(@"Permission denied \((?<methods>[^)]*)\)")]
        private static partial Regex PermissionDenied();

        [Test(Description = "MimirCLI README: 'Over SSH a login signs in with a key or a one-time password, never with its password' - the server offers 'publickey' and the one-time password methods, and never 'password'.")]
        public async Task KeysAndOneTimePasswords_AreOffered_NeverPasswords()
        {

            var (exitCode, _, stderr) = await Ssh(Scenario.Admin.Login, null, [ "-T", "127.0.0.1" ]);

            Assert.That(exitCode, Is.EqualTo(255), stderr);

            var denied = PermissionDenied().Match(stderr);
            Assert.That(denied.Success, Is.True, stderr);

            var methods = denied.Groups["methods"].Value.Split(',');
            Assert.That(methods, Does.Contain("publickey"));
            Assert.That(methods, Does.Not.Contain("password"));
            Assert.That(methods, Is.SubsetOf([ "publickey", "keyboard-interactive", "totp@open.charging.cloud" ]));

        }

        [Test(Description = "A key the server was never told about is refused - for a login of @admins as for any other.")]
        public async Task UnknownKey_IsRefused()
        {

            var (exitCode, stdout, stderr) = await Ssh(Scenario.Admin.Login, Target.UnknownKeyFile, [ "-tt", "127.0.0.1" ], "quit\r");

            Assert.That(exitCode,                    Is.EqualTo(255), stderr);
            Assert.That(PermissionDenied().IsMatch(stderr), Is.True, stderr);
            Assert.That(stdout,                      Does.Not.Contain(SignedIn));

        }

        [Test(Description = "A key that belongs to another login does not sign in as this one: alice's key is not admin's.")]
        public async Task AnotherLoginsKey_IsRefused()
        {

            var (exitCode, stdout, stderr) = await Ssh(Scenario.Admin.Login, Target.KeyFileOf(Scenario.Alice.Login), [ "-tt", "127.0.0.1" ], "quit\r");

            Assert.That(exitCode,                    Is.EqualTo(255), stderr);
            Assert.That(PermissionDenied().IsMatch(stderr), Is.True, stderr);
            Assert.That(stdout,                      Does.Not.Contain(SignedIn));

        }

        [Test(Description = "PLAN.md L5 and Mimir phase 5: no port forwarding - 'ssh -W' (a direct-tcpip channel) to the server's own web port is refused.")]
        public async Task Forwarding_IsRefused()
        {

            var web = Target.HttpBase.Port;

            var (exitCode, stdout, stderr) = await Ssh(Scenario.Admin.Login, Target.KeyFileOf(Scenario.Admin.Login), [ "-W", $"127.0.0.1:{web}", "127.0.0.1" ], "GET / HTTP/1.0\r\n\r\n");

            Assert.That(exitCode, Is.Not.Zero, stderr);
            Assert.That(stdout,   Does.Not.Contain("HTTP/1."), "nothing came back through the channel");

        }

        [Test(Description = "MimirCLI README: the banner shows the host key's fingerprint, so that the first connection can be checked against it - and it is the key the server presents.")]
        public async Task HostKey_IsTheOneTheBannerShows()
        {

            // A connection that gets as far as the host key, whatever comes after.
            await Ssh(Scenario.Admin.Login, Target.KeyFileOf(Scenario.Admin.Login), [ "-T", "127.0.0.1", "who" ]);

            var (exitCode, stdout, stderr) = await OpenSsh.RunAsync(OpenSsh.SshKeygen, [ "-l", "-f", Target.KnownHostsFile ]);

            Assert.That(exitCode, Is.Zero, stderr);

            // "256 SHA256:... [127.0.0.1]:port (ED25519)" - the banner: "ssh-ed25519 SHA256:..."
            var fingerprint = Target.HostKeyFingerprint.Split(' ')[1];

            Assert.That(stdout, Does.Contain(fingerprint));
            Assert.That(stdout, Does.Contain("(ED25519)"));

        }

    }

}
