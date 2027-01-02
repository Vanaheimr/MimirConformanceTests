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

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.HttpApi.Tests
{

    /// <summary>
    /// Mimir README, "The HTTP API": "One address has at most 100 connections
    /// open at once (MaxConnectionsPerAddress ...), so that it cannot hold all
    /// there are".
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.Selected))]
    public sealed class ConnectionLimitTests(String TargetName) : TargetTestBase(TargetName)
    {

        protected override Boolean TargetPerTest => true;

        private async Task<Int32> StatusFrom(IPAddress From)

            => (await RawHttp.Exchange(Target, RawHttp.Head(Target, "GET", "/" + MimirApi.Status, "Connection: close"), From: From)).StatusCode;

        /// <summary>Whether the server closes the connection although nothing was sent, within this time.</summary>
        private static async Task<Boolean> IsClosed(Socket Connection, TimeSpan Within)
        {

            using var timeout = new CancellationTokenSource(Within);

            try
            {
                return await Connection.ReceiveAsync(new Byte[1], timeout.Token) == 0;
            }
            catch (SocketException)
            {
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }

        }

        [Test(Description = "A hundred connections from one address stay open, the next is closed; somebody at another address is answered; where they end, there is room again.")]
        public async Task OneAddress_HasAHundredConnections_AndNoMore()
        {

            var from  = IPAddress.Parse("127.0.0.21");
            var other = IPAddress.Parse("127.0.0.22");
            var open  = new List<Socket>();

            async Task<Socket> Connect()
            {
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                open.Add(socket);
                socket.Bind(new IPEndPoint(from, 0));
                await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, Target.HttpBase.Port));
                return socket;
            }

            try
            {

                for (var i = 0; i < 100; i++)
                    await Connect();

                Assert.That(await IsClosed(await Connect(), TimeSpan.FromSeconds(10)), Is.True, "the 101st");

                Assert.That(await StatusFrom(other), Is.EqualTo(200), "another address");

                // Those before it were not the ones to go.
                Assert.That(await Task.WhenAll(open.Take(100).Select(socket => IsClosed(socket, TimeSpan.FromSeconds(1)))),
                            Has.All.False, "the hundred");

            }
            finally
            {
                open.ForEach(socket => socket.Dispose());
            }

            Int32? status = null;

            for (var i = 0; i < 50 && status is null; i++)
                try
                {
                    status = await StatusFrom(from);
                }
                catch (Exception e) when (e is IOException or SocketException or InvalidDataException)
                {
                    await Task.Delay(100);
                }

            Assert.That(status, Is.EqualTo(200), "from there, once they have ended");

        }

    }

}
