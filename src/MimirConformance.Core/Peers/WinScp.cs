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

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

using NUnit.Framework;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// WinSCP (winscp.net) in its scripting mode, WinSCP.com. A session is a
    /// script: open, the commands, exit - with "option batch abort", so the
    /// first command that fails ends it, and the exit code says whether all
    /// succeeded. /ini=nul keeps the user's own WinSCP settings out.
    /// </summary>
    public static partial class WinScp
    {

        #region Session

        public sealed partial record Session(Int32 ExitCode, String Output)
        {

            [GeneratedRegex(@"^(?<mode>[Dd-]\S{9})\s+\d+\s+(?:\S+\s+)*?\d+\s+\w{3}\s+\d+\s+[\d:]+\s+\d{4} (?<name>.+?)\r?$", RegexOptions.Multiline)]
            private static partial Regex LongLine();

            public Boolean Succeeded
                => ExitCode == 0;

            /// <summary>
            /// The modes an "ls" listed, by name and without "..".
            /// </summary>
            public IReadOnlyDictionary<String, String> Modes
                => LongLine().Matches(Output).
                              Where       (match => match.Groups["name"].Value != "..").
                              ToDictionary(match => match.Groups["name"].Value, match => match.Groups["mode"].Value);

            /// <summary>
            /// The names an "ls" listed, without "..".
            /// </summary>
            public IEnumerable<String> Names
                => Modes.Keys;

            public override String ToString()
                => $"--- WinSCP exit {ExitCode} ---\n{Output}";

        }

        #endregion


        #region WhyUnavailable(out Program)

        /// <summary>
        /// Null where WinSCP.com is there: named in MIMIR_WINSCP, where its
        /// installer puts it, or on the PATH. Otherwise why not, for Assert.Ignore.
        /// </summary>
        public static String? WhyUnavailable(out String Program)
        {

            Program = "";

            if (!OperatingSystem.IsWindows())
                return "WinSCP is a Windows program.";

            var candidates = new List<String?> {
                                 Environment.GetEnvironmentVariable("MIMIR_WINSCP"),
                                 Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "WinSCP", "WinSCP.com"),
                                 Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),    "WinSCP", "WinSCP.com"),
                                 Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "WinSCP", "WinSCP.com")
                             };

            foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                candidates.Add(Path.Combine(directory, "WinSCP.com"));

            Program = candidates.FirstOrDefault(candidate => !String.IsNullOrEmpty(candidate) && File.Exists(candidate)) ?? "";

            return Program.Length > 0
                       ? null
                       : "WinSCP.com is not installed - winget install WinSCP.WinSCP, or name it in MIMIR_WINSCP.";

        }

        #endregion

        #region Quote(Text)

        /// <summary>A word of a script, in double quotes.</summary>
        public static String Quote(String Text)
            => "\"" + Text.Replace("\"", "\"\"") + "\"";

        #endregion

        #region RunAsync(Program, Work, Open, Commands)

        /// <summary>
        /// One session: the "open" command given, the commands, exit. The script
        /// and WinSCP's log of it stay in the directory Work.
        /// </summary>
        public static async Task<Session> RunAsync(String               Program,
                                                   String               Work,
                                                   String               Open,
                                                   IEnumerable<String>  Commands)
        {

            var script = Path.Combine(Work, $"script-{Guid.NewGuid():N}.txt");
            await File.WriteAllLinesAsync(script, [ "option batch abort", "option confirm off", Open, .. Commands, "exit" ], new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            var start  = new ProcessStartInfo(Program) {
                             RedirectStandardOutput  = true,
                             RedirectStandardError   = true,
                             RedirectStandardInput   = true,
                             StandardOutputEncoding  = Encoding.UTF8,
                             UseShellExecute         = false
                         };

            start.ArgumentList.Add("/ini=nul");
            start.ArgumentList.Add($"/log={Path.ChangeExtension(script, ".log")}");
            start.ArgumentList.Add($"/script={script}");

            using var process = Process.Start(start)!;
            process.StandardInput.Close();

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail($"WinSCP did not end within 5 minutes:\n{await stdout}");
            }

            var session = new Session(process.ExitCode, await stdout + await stderr);

            TestContext.Out.WriteLine($"--- script ---\n{String.Join("\n", Commands)}\n{session}");

            return session;

        }

        #endregion

    }

}
