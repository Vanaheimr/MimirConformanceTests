/*
 * Copyright (c) 2010-2027 GraphDefined GmbH <achim.friedland@graphdefined.com>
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

using System.Net;
using System.Net.Sockets;
using System.Text;

using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod.SSH;
using org.GraphDefined.Vanaheimr.Hermod.SSH.Client;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Sftp.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// How many connections one address may have over SSH (Mimir README, "The
    /// HTTP API"; MimirCLI README, "What the server does by itself"): three that
    /// have not signed in, a hundred in all - so that it cannot hold all there are.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithSftp))]
    public sealed class SshConnectionLimitTests(String TargetName) : SshSignInFixture(TargetName)
    {

        protected override Boolean TargetPerTest => true;

        /// <summary>
        /// A connection that says nothing: with the line the server greets with
        /// (RFC 4253 §4.2), or null where it was closed without one.
        /// </summary>
        private async Task<(TcpClient Connection, String? Greeting)> Silent(String From)
        {

            var tcp = new TcpClient(new IPEndPoint(System.Net.IPAddress.Parse(From), 0));
            await tcp.ConnectAsync(System.Net.IPAddress.Loopback, Target.SshPort);

            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var buffer = new Byte[256];
                var read   = await tcp.GetStream().ReadAsync(buffer, timeout.Token);
                return (tcp, read > 0 ? Encoding.ASCII.GetString(buffer, 0, read) : null);
            }
            catch (IOException)
            {
                return (tcp, null);
            }

        }

        [Test(Description = "Mimir README: 'over SSH, at most 3 that have not signed in yet' - a fourth from there is closed without a word; another address is served; one that ends, or signs in, makes room.")]
        public async Task ThreeThatHaveNotSignedIn_AndNoFourth()
        {

            var from = NewAddress();
            var open = new List<TcpClient>();

            try
            {

                // Signed in, they do not count among the three.
                await using var first  = await RawSftp.Connect(Target, Alice.Login, From: from);
                await using var second = await RawSftp.Connect(Target, Alice.Login, From: from);

                for (var i = 1; i <= 3; i++)
                {
                    var (connection, greeting) = await Silent(from);
                    open.Add(connection);
                    Assert.That(greeting, Does.StartWith("SSH-2.0-"), $"connection {i}");
                }

                var (fourth, answer) = await Silent(from);
                open.Add(fourth);
                Assert.That(answer, Is.Null, "the fourth");

                AssertRefused (await WithKey(Alice, from),         "with the key, from there");
                AssertSignedIn(await WithKey(Alice, NewAddress()), "from another address");

                Assert.That((await first.Attributes("/shared")).Status, Is.EqualTo(SftpStatus.Ok), "those signed in go on");

                open[0].Close();

                String? freed = null;
                for (var i = 0; i < 50 && freed is null; i++)
                {
                    await Task.Delay(100);
                    (var again, freed) = await Silent(from);
                    open.Add(again);
                }

                Assert.That(freed, Does.StartWith("SSH-2.0-"), "one ended, there is room for another");

            }
            finally
            {
                open.ForEach(connection => connection.Dispose());
            }

        }

        [Test(Description = "Mimir README: 'One address has at most 100 connections open at once ..., so that it cannot hold all there are' - with alice's hundred open from one address, somebody at another still signs in (FINDINGS S-9).")]
        [Category(TestCategories.Slow)]
        [Category(TestCategories.KnownIssue)]
        public async Task OneAddress_CannotHoldAllThereAre()
        {

            var key   = OpenSshPrivateKey.Parse(await File.ReadAllTextAsync(Target.KeyFileOf(Alice.Login)!)).Key;
            var open  = new List<SSHClient>();
            var until = "";

            try
            {

                // Hermod's client, as a hundred processes of ssh would be a test of the machine.
                try
                {
                    for (var i = 1; i <= 110; i++)
                        open.Add(await SSHClient.Connect("127.0.0.1", IPPort.Parse((UInt16) Target.SshPort),
                                                         new SSHClientOptions {
                                                             Username       = User_Id.Parse(Alice.Login),
                                                             Credentials    = [ key ],
                                                             ConnectTimeout = TimeSpan.FromSeconds(15),
                                                             VerifyHostKey  = _ => true
                                                         }));
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    until = $"{e.GetType().Name}: {e.Message}";
                }

                TestContext.Out.WriteLine($"{open.Count} connections from one address, then: {until}");

                Assert.That(open, Has.Count.GreaterThanOrEqualTo(90).And.Count.LessThanOrEqualTo(100), $"'at most 100': {until}");

                AssertSignedIn(await WithKey(Bob, NewAddress()), $"bob, from another address, with {open.Count} connections of alice's open");

            }
            finally
            {
                await Task.WhenAll(open.Select(client => client.DisposeAsync().AsTask()));
            }

        }

    }

}
