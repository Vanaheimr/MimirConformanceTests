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
    /// A target that serves SSH: where, with which host key, and the key files
    /// its logins sign in with.
    /// </summary>
    public interface IMimirSshTarget : IMimirTarget
    {

        /// <summary>
        /// The address the SSH port is on: 127.0.0.1, or the one the target
        /// was started on for clients elsewhere.
        /// </summary>
        String   SshHost             { get; }

        /// <summary>The SSH port.</summary>
        Int32    SshPort             { get; }

        /// <summary>The host key as the server announces it: "ssh-ed25519 SHA256:...".</summary>
        String   HostKeyFingerprint  { get; }

        /// <summary>A known_hosts file of the target's own.</summary>
        String   KnownHostsFile      { get; }

        /// <summary>
        /// The private key file of a login that has an authorized key, or null.
        /// </summary>
        String?  KeyFileOf(String Login);

        /// <summary>
        /// A second key file of a login that has two authorized keys (the
        /// administrator's laptop, say), or null.
        /// </summary>
        String?  SecondKeyFileOf(String Login);

        /// <summary>
        /// A key file the server has never been told about.
        /// </summary>
        String   UnknownKeyFile      { get; }

        /// <summary>
        /// Where a file of the scenario lies on disk - for tests that check
        /// what the server did to the disk, not what it says it did.
        /// </summary>
        String   DiskPath(ScenarioFile File);

        /// <summary>
        /// What the server wrote so far, line by line, where the target sees
        /// it; nothing otherwise.
        /// </summary>
        IReadOnlyList<String> Output  => [];

    }

}
