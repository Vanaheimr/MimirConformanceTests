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

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// The program OpenSSH's ssh asks instead of somebody at a keyboard
    /// (SSH_ASKPASS, since OpenSSH 8.4 also without a display): it gives the
    /// answers of the test one after the other, and keeps what it was asked.
    /// </summary>
    public sealed class SshAskPass : IDisposable
    {

        #region Data

        private readonly String directory = Directory.CreateTempSubdirectory("mimir-askpass-").FullName;

        #endregion

        #region Properties

        /// <summary>How many answers it has.</summary>
        public Int32  Answers  { get; }

        /// <summary>What ssh has to find in its environment.</summary>
        public IReadOnlyDictionary<String, String>  Environment  { get; }

        /// <summary>The questions it was asked so far, in their order.</summary>
        public IReadOnlyList<String>  Asked
            => File.Exists(Path.Combine(directory, "asked"))
                   ? [ .. File.ReadAllLines(Path.Combine(directory, "asked")).Select(line => line.Trim().Trim('"')).Where(line => line.Length > 0) ]
                   : [ ];

        #endregion

        #region Constructor(s)

        /// <param name="Answers">The answers - letters and digits, or such as no shell reads anything into - in their order; asked once more, it has none.</param>
        public SshAskPass(params String[] Answers)
        {

            this.Answers = Answers.Length;

            for (var i = 0; i < Answers.Length; i++)
                File.WriteAllText(Path.Combine(directory, $"answer-{i + 1}"), Answers[i] + "\n");

            var numbers = String.Join(' ', Enumerable.Range(1, Answers.Length));
            var program = Path.Combine(directory, OperatingSystem.IsWindows() ? "askpass.cmd" : "askpass.sh");

            // Each answer is given once: the file goes with it.
            File.WriteAllText(program,
                              OperatingSystem.IsWindows()
                                  ? "@echo off\r\n" +
                                    "echo %* >>\"%~dp0asked\"\r\n" +
                                    $"for %%i in ({numbers}) do if exist \"%~dp0answer-%%i\" (type \"%~dp0answer-%%i\" & del \"%~dp0answer-%%i\" & exit /b 0)\r\n" +
                                    "exit /b 1\r\n"
                                  : "#!/bin/sh\n" +
                                    "d=$(dirname \"$0\")\n" +
                                    "echo \"$*\" >>\"$d/asked\"\n" +
                                    $"for i in {numbers}; do if [ -f \"$d/answer-$i\" ]; then cat \"$d/answer-$i\"; rm \"$d/answer-$i\"; exit 0; fi; done\n" +
                                    "exit 1\n",
                              new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            Environment = new Dictionary<String, String> {
                              [ "SSH_ASKPASS" ]          = program,
                              [ "SSH_ASKPASS_REQUIRE" ]  = "force"
                          };

        }

        #endregion

        public void Dispose()
        {
            try { Directory.Delete(directory, recursive: true); } catch (IOException) { }
        }

    }

}
