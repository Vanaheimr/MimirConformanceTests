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
using System.Text.RegularExpressions;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.WebDav.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// What a client did in its container: its exit code, its output, and the
    /// exit code of each command of the session, in order.
    /// </summary>
    public sealed record ContainerRun(Int32 ExitCode, String StdOut, String StdErr)
    {

        /// <summary>
        /// The exit code of each command, as the session's "@@ code" lines give them.
        /// </summary>
        public IReadOnlyList<Int32> Outcomes
            => [ .. Regex.Matches(StdOut, @"^@@ (\d+)$", RegexOptions.Multiline).Select(match => Int32.Parse(match.Groups[1].Value)) ];

        /// <summary>
        /// What the client wrote, both streams.
        /// </summary>
        public String Output
            => StdOut + "\n" + StdErr;

        public override String ToString()
            => $"--- exit {ExitCode} ---\n{StdOut}\n--- stderr ---\n{StdErr}";

    }

    /// <summary>
    /// L2 with a client that needs root or a desktop's plumbing - gio on a D-Bus
    /// session, davfs2 with FUSE: run in a container of interop/clients
    /// (Debian's packages), with Linux's network, so that it reaches the target
    /// where Linux does. The fixture's directory in Linux is the same path in
    /// the container.
    /// </summary>
    public abstract class ContainerClientFixture(String TargetName) : LinuxClientFixture(TargetName)
    {

        protected const String Image = "mimir-interop-clients";

        /// <summary>
        /// The exit code of a session whose sign-in failed: none of its commands ran.
        /// </summary>
        protected const Int32 NotSignedIn = 90;

        private static readonly SemaphoreSlim  building = new (1, 1);
        private static          Boolean        built;

        /// <summary>
        /// What docker run needs for this client, beyond the network and the directory.
        /// </summary>
        protected abstract String DockerOptions { get; }


        protected override async Task<String?> WhyNotReady()
        {

            var (docker, _, _) = await LinuxPeer.RunAsync("docker info >/dev/null 2>&1", TimeSpan.FromSeconds(60));
            if (docker != 0)
                return "Docker is not reachable from Linux - gio and davfs2 run in a container (interop/clients).";

            await building.WaitAsync();
            try
            {
                if (!built)
                {

                    var (code, stdout, stderr) = await LinuxPeer.RunAsync($"docker build -q -t {Image} {LinuxPeer.Quote(LinuxPeer.ToLinuxPath(Path.Combine(RepositoryRoot.Path, "interop", "clients")))}",
                                                                          TimeSpan.FromMinutes(20));

                    Assert.That(code, Is.Zero, $"docker build of interop/clients\n{stdout}\n{stderr}");
                    built = true;

                }
            }
            finally
            {
                building.Release();
            }

            return null;

        }

        /// <summary>
        /// What the clients made in the fixture's directory belongs to root -
        /// removed from inside a container.
        /// </summary>
        [OneTimeTearDown]
        public async Task RemoveWhatRootMade()
        {
            if (Work.Length > 0 && built)
                await LinuxPeer.RunAsync($"docker run --rm -v {LinuxPeer.Quote(Work)}:/work {Image} sh -c 'rm -rf /work/* /work/.[!.]*'", TimeSpan.FromMinutes(2));
        }


        /// <summary>
        /// Runs a script in a fresh container, as root.
        /// </summary>
        protected async Task<ContainerRun> Container(String Script)
        {

            var file = $"{Work}/script-{Guid.NewGuid():N}.sh";
            await WriteLinuxFile(file, Encoding.UTF8.GetBytes(Script));

            var (code, stdout, stderr) = await LinuxPeer.RunAsync(
                                             $"timeout 600 docker run --rm --network host -e LANG=C.UTF-8 -v {LinuxPeer.Quote(Work)}:{LinuxPeer.Quote(Work)} {DockerOptions} {Image} sh {LinuxPeer.Quote(file)}",
                                             TimeSpan.FromMinutes(11));

            var run = new ContainerRun(code, stdout, stderr);

            TestContext.Out.WriteLine($"--- script ---\n{Script}\n{run}");

            return run;

        }

        /// <summary>
        /// The commands of a session, each followed by a line "@@ exit code".
        /// </summary>
        protected static String Commands(IEnumerable<String> Commands)
            => String.Join("\n", Commands.Select(command => $"{command}\necho \"@@ $?\""));

        protected static String Q(String Text)
            => LinuxPeer.Quote(Text);

        /// <summary>
        /// The exit codes of a session's commands: 0 where it is to succeed,
        /// anything else where it is to fail.
        /// </summary>
        protected static void AssertOutcomes(ContainerRun Run, params Boolean[] Succeeded)
        {

            Assert.That(Run.ExitCode, Is.Not.EqualTo(NotSignedIn), "signed in\n" + Run);
            Assert.That(Run.Outcomes, Has.Count.EqualTo(Succeeded.Length), "every command ran\n" + Run);

            for (var i = 0; i < Succeeded.Length; i++)
                Assert.That(Run.Outcomes[i] == 0, Is.EqualTo(Succeeded[i]), $"command {i + 1} {(Succeeded[i] ? "succeeds" : "fails")}\n{Run}");

        }

        /// <summary>
        /// The top segment of every mount the login may read, and "home".
        /// </summary>
        protected IEnumerable<String> TopLevelOf(ScenarioLogin Login)
            => Target.Scenario.Mounts.Where (mount => Scenario.MayRead(Login, mount)).
                                      Select(mount => mount.Path.Split('/', StringSplitOptions.RemoveEmptyEntries)[0]).
                                      Append("home").
                                      Distinct();

    }

}
