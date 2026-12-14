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

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// One sub-test of a litmus run.
    /// </summary>
    public sealed record LitmusResult(String   Suite,
                                      Int32    Number,
                                      String   Name,
                                      String   Outcome,
                                      String   Detail);

    /// <summary>
    /// What a litmus run printed, read line by line: the sub-tests with their
    /// outcome ("pass", "FAIL", "WARNING", "SKIPPED") and the summary per suite.
    /// </summary>
    public static partial class LitmusOutput
    {

        [GeneratedRegex(@"\x1B\[[0-9;]*[A-Za-z]")]
        private static partial Regex Ansi();

        [GeneratedRegex(@"^-> running `(?<suite>[^']+)':")]
        private static partial Regex Running();

        [GeneratedRegex(@"^\s*(?<n>\d+)\.\s+(?<name>\S+?)\.*\s+(?<rest>.*)$")]
        private static partial Regex SubTest();

        [GeneratedRegex(@"^<- summary for `(?<suite>[^']+)': of (?<run>\d+) tests run: (?<passed>\d+) passed, (?<failed>\d+) failed")]
        private static partial Regex Summary();

        public static (IReadOnlyList<LitmusResult> Results, IReadOnlyDictionary<String, (Int32 Run, Int32 Passed, Int32 Failed)> Summaries) Parse(String Output)
        {

            var results    = new List<LitmusResult>();
            var summaries  = new Dictionary<String, (Int32, Int32, Int32)>();
            var suite      = "";

            foreach (var raw in Output.Split('\n'))
            {

                // litmus redraws a sub-test's line when it finishes ("\r" and the
                // line again, with its outcome) and colours the outcome.
                var line = Ansi().Replace(raw[(raw.LastIndexOf('\r') + 1)..], "");

                if (Running().Match(line) is { Success: true } running)
                {
                    suite = running.Groups["suite"].Value;
                    continue;
                }

                if (Summary().Match(line) is { Success: true } summary)
                {
                    summaries[summary.Groups["suite"].Value] = (Int32.Parse(summary.Groups["run"].Value),
                                                                Int32.Parse(summary.Groups["passed"].Value),
                                                                Int32.Parse(summary.Groups["failed"].Value));
                    continue;
                }

                if (SubTest().Match(line) is { Success: true } subTest)
                {

                    var rest    = subTest.Groups["rest"].Value.Trim();
                    var outcome = rest.StartsWith("pass")    ? "pass"
                                : rest.StartsWith("FAIL")    ? "FAIL"
                                : rest.StartsWith("WARNING") ? "WARNING"
                                : rest.StartsWith("SKIPPED") ? "SKIPPED"
                                : rest;

                    results.Add(new LitmusResult(suite, Int32.Parse(subTest.Groups["n"].Value), subTest.Groups["name"].Value, outcome, rest));

                }

            }

            return (results, summaries);

        }


        /// <summary>
        /// A record of what a server reports besides "pass", from
        /// interop/reference-servers/expected: one line per sub-test, suite,
        /// test and outcome separated by tabs; '#' starts a comment.
        /// </summary>
        public static HashSet<(String Suite, String Test, String Outcome)> LoadExpected(String FileName)

            => File.ReadAllLines(Path.Combine(RepositoryRoot.Path, "interop", "reference-servers", "expected", FileName)).
                    Select(line => line.Split('#')[0].TrimEnd()).
                    Where (line => line.Length > 0).
                    Select(line => line.Split('\t')).
                    Select(parts => (parts[0], parts[1], parts[2])).
                    ToHashSet();

    }

}
