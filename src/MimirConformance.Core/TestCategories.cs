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
    /// The NUnit categories the workflows filter on.
    /// </summary>
    public static class TestCategories
    {

        /// <summary>
        /// Asserts what the specification says while the code under test does
        /// not yet: red until the finding in FINDINGS.md is fixed. The CI gate
        /// leaves these out; the nightly runs them as a report.
        /// </summary>
        public const String KnownIssue  = "KnownIssue";

        /// <summary>
        /// Needs WSL on Windows (or Linux itself) and a peer installed there.
        /// </summary>
        public const String WSL         = "WSL";

        /// <summary>
        /// Needs Docker: reference servers, FUSE mounts.
        /// </summary>
        public const String Docker      = "Docker";

        /// <summary>
        /// Slow: sleeps, large transfers, many connections.
        /// </summary>
        public const String Slow        = "Slow";

    }

}
