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
    /// What a target speaks. A test asks for the features it needs and is
    /// ignored on a target without them.
    /// </summary>
    [Flags]
    public enum TargetFeatures
    {

        None              = 0,

        /// <summary>Mimir's own HTTP API below /api/v1 (Mimir README, "The HTTP API").</summary>
        HttpApi           = 1 << 0,

        /// <summary>The target speaks TLS on its HTTP port.</summary>
        Tls               = 1 << 1,

        /// <summary>The test can change logins and grants while the target runs (<see cref="IMimirAdministration"/>).</summary>
        Administration    = 1 << 2,

        /// <summary>MimirCLI's command line over SSH, for the logins of @admins with a key (Mimir phase 5).</summary>
        SshCommandLine    = 1 << 3,

        /// <summary>The target is the MimirCLI program, with its switches, banner and configuration folder.</summary>
        Program           = 1 << 4,

        /// <summary>WebDAV class 1 (RFC 4918 §18.1).</summary>
        WebDav1           = 1 << 8,

        /// <summary>WebDAV class 2: locking (RFC 4918 §18.2).</summary>
        WebDav2           = 1 << 9,

        /// <summary>SFTP version 3 over SSH.</summary>
        Sftp              = 1 << 10

    }

}
