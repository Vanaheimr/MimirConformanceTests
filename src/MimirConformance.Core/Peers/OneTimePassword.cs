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

using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.SSH;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// The time-based one-time passwords of Mimir's README: 12 Base62
    /// characters, made of the login's secret anew every 30 seconds - by
    /// Hermod's generator, as no other program makes this format.
    /// </summary>
    public static class OneTimePassword
    {

        /// <summary>How long one is the current one.</summary>
        public static readonly TimeSpan Slot = TimeSpan.FromSeconds(30);

        /// <summary>The one of this secret, now or so much later or earlier.</summary>
        public static String Of(String Secret, TimeSpan Later = default)
            => HermodTotpKeyboardInteractive.Generate(new TOTPConfig(Secret), DateTimeOffset.UtcNow + Later);

        /// <summary>
        /// Wait until the current one stays the current one for at least this
        /// long - for a test that gives the one before, which the next slot
        /// would make one too old.
        /// </summary>
        public static async Task<Boolean> SlotLasts(TimeSpan AtLeast)
        {

            var left = Slot - TimeSpan.FromMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() % (Int64) Slot.TotalMilliseconds);

            if (left < AtLeast)
                await Task.Delay(left + TimeSpan.FromMilliseconds(200));

            return left < AtLeast;

        }

    }

}
