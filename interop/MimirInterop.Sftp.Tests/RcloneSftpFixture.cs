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

using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Sftp.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// rclone (github.com/rclone/rclone, built in ~/libs/rclone) with remotes of
    /// its sftp backend in a configuration file of the fixture's own: a login
    /// with its key each, and the target's host key and no other.
    /// </summary>
    public abstract class RcloneSftpFixture(String TargetName) : LinuxSftpClientFixture(TargetName)
    {

        protected const String Rclone = "$HOME/libs/rclone/rclone";

        /// <summary>
        /// The characters Mimir's names cannot have (Mimir README, VirtualPath:
        /// those Windows cannot store), which rclone then writes as others - as
        /// it does for OneDrive or a local disk of Windows.
        /// </summary>
        protected const String WindowsNames = "Slash,LtGt,DoubleQuote,Colon,Question,Asterisk,Pipe,BackSlash,Ctl,Del,RightSpace,RightPeriod,InvalidUtf8,Dot";

        protected String Config => Work + "/rclone.conf";

        [OneTimeSetUp]
        public async Task WriteTheConfiguration()
        {

            await WriteLinuxFile(Work + "/known_hosts", Encoding.ASCII.GetBytes(await KnownHostsLine() + "\n"));

            var remotes = new StringBuilder();

            void Remote(String Name, ScenarioLogin Login, String Key, String More = "")
                => remotes.Append($"""
                                   [{Name}]
                                   type = sftp
                                   host = {Target.SshHost}
                                   port = {Target.SshPort}
                                   user = {Login.Login}
                                   key_file = {Key}
                                   known_hosts_file = {Work}/known_hosts
                                   {More}

                                   """);

            var alice = await LinuxKey(Alice);

            Remote("alice",         Alice, alice);
            Remote("alice-windows", Alice, alice, $"encoding = {WindowsNames}");
            Remote("carol",         Carol, await LinuxKey(Carol));
            Remote("wrong",         Alice, await LinuxKey(Bob));

            await WriteLinuxFile(Config, Encoding.UTF8.GetBytes(remotes.ToString()));

        }

    }

}
