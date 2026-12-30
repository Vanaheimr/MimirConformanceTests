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

using System.Text;
using System.Text.RegularExpressions;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Sftp.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// Midnight Commander in a terminal of tmux, in Linux: keys go in with
    /// send-keys, the screen comes back with capture-pane. Its HOME, its
    /// known_hosts and its ssh-agent are its own, so that nothing of the user's
    /// is read or changed. (Only ~/.ssh/config it looks for in the real home,
    /// whatever HOME says.) Nothing here waits for a time to pass: every step
    /// waits for what the screen has to show next.
    /// </summary>
    public sealed partial class MidnightCommander : IAsyncDisposable
    {

        #region Screen

        /// <summary>
        /// What the terminal showed at one moment.
        /// </summary>
        public sealed partial record Screen(String Text)
        {

            private String[] Rows
                => Text.Split('\n');

            [GeneratedRegex(@"┌─+ (?<title>[^─┐│]+) ─+┐")]
            private static partial Regex BoxTop();

            /// <summary>
            /// The dialogs that are open, by their titles. The first two rows
            /// are the menu and the tops of the panels.
            /// </summary>
            public IReadOnlyList<String> Dialogs
                => [ .. Rows.Skip(2).SelectMany(row => BoxTop().Matches(row)).Select(match => match.Groups["title"].Value) ];

            /// <summary>
            /// What a dialog says and offers, or null where it is not open.
            /// </summary>
            public String? Dialog(String Title)
            {

                var rows = Rows;

                for (var i = 2; i < rows.Length; i++)
                    foreach (Match top in BoxTop().Matches(rows[i]))
                        if (top.Groups["title"].Value == Title)
                            return String.Join('\n', rows.Skip(i + 1).
                                                          TakeWhile(row => row.Length > top.Index && row[top.Index] != '└').
                                                          Select   (row => row.Substring(top.Index, Math.Min(top.Length, row.Length - top.Index)).Trim('│', '├', '┤', '─', ' ')).
                                                          Where    (row => row.Length > 0));

                return null;

            }

            /// <summary>Whether the panels are there and no dialog is over them.</summary>
            public Boolean IsIdle
                => Rows.Length > 3 && Rows[1].StartsWith('┌') && Text.Contains("10Quit") && Dialogs.Count == 0;

            /// <summary>The top line of the right panel, which says where it is.</summary>
            public String RightPath
                => Rows.Length > 1 && Rows[1].IndexOf("┐┌", StringComparison.Ordinal) is var middle and > 0 ? Rows[1][(middle + 1)..] : "";

            private IReadOnlyList<String> Names(Int32 Column)

                => [ .. Rows.Skip(3).
                             TakeWhile(row     => !row.StartsWith('├')).
                             Select   (row     => row.Split('│')).
                             Where    (columns => columns.Length > 8 && columns[Column].Trim().Length > 0).
                             Select   (columns => columns[Column][1..].TrimEnd()).      // the first character is the kind: '/', '*', ' '
                             Where    (name    => name != "..") ];

            /// <summary>The names in the left panel, without "..".</summary>
            public IReadOnlyList<String> Left   => Names(1);

            /// <summary>The names in the right panel, without "..".</summary>
            public IReadOnlyList<String> Right  => Names(5);

            /// <summary>
            /// The line below each panel, which names what its cursor is on.
            /// </summary>
            public (String Left, String Right) Cursor
            {
                get
                {
                    var columns = Rows.SkipWhile(row => !row.StartsWith('├')).Skip(1).FirstOrDefault()?.Split('│') ?? [];
                    return columns.Length > 3 ? (columns[1].Trim(' ', '/', '*'), columns[3].Trim(' ', '/', '*')) : ("", "");
                }
            }

            public override String ToString()
                => "--- mc ---\n" + Text;

        }

        #endregion

        #region Data

        /// <summary>
        /// How long a step may take. Waiting ends as soon as the screen shows
        /// what it has to; the time is for a machine under load.
        /// </summary>
        public static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

        private readonly String tmux;

        #endregion

        #region Properties

        /// <summary>The HOME of this mc, in Linux.</summary>
        public String  Home          { get; }

        /// <summary>The screen as it was last seen.</summary>
        public Screen  LastScreen    { get; private set; } = new ("");

        #endregion

        #region Constructor(s)

        private MidnightCommander(String Home)
        {
            this.Home  = Home;
            this.tmux  = $"LC_ALL=C.UTF-8 tmux -S {Home}/tmux -f /dev/null";
        }

        #endregion


        #region (static) WhyUnavailable()

        /// <summary>
        /// Null where mc with its SFTP client, tmux and OpenSSH's tools are in
        /// Linux; otherwise what is missing, for Assert.Ignore.
        /// </summary>
        public static async Task<String?> WhyUnavailable()
        {

            var (_, missing, _) = await LinuxPeer.RunAsync("for p in mc tmux ssh-agent ssh-add ssh-keyscan; do command -v $p >/dev/null || echo $p; done; " +
                                                           "mc --version 2>/dev/null | grep -q libssh2 || echo 'mc built with libssh2'",
                                                           TimeSpan.FromSeconds(30));

            return missing.Trim().Length == 0
                       ? null
                       : $"missing in Linux: {String.Join(", ", missing.Split('\n', StringSplitOptions.RemoveEmptyEntries))} - apt-get install mc tmux openssh-client";

        }

        #endregion

        #region (static) Start(Work, Left, Right, KeyFile, KnownHosts)

        /// <summary>
        /// Start mc with these two panels - directories, or sftp:// URLs -, the
        /// left one active. It signs in with the key given, from an agent, or
        /// has none; it knows the hosts given.
        /// </summary>
        public static async Task<MidnightCommander> Start(String   Work,
                                                          String   Left,
                                                          String   Right,
                                                          String?  KeyFile,
                                                          String   KnownHosts)
        {

            var home  = $"{Work}/mc-{Guid.NewGuid():N}";
            var mc    = $"mc -u {LinuxPeer.Quote(Left)} {LinuxPeer.Quote(Right)}";
            var start = $"""
                         unset SSH_AUTH_SOCK SSH_AGENT_PID XDG_CONFIG_HOME XDG_DATA_HOME XDG_CACHE_HOME MC_HOME MC_PROFILE_ROOT
                         export HOME={home} LC_ALL=C.UTF-8
                         cd {home}
                         {(KeyFile is null ? "exec " + mc : $"exec ssh-agent sh -c {LinuxPeer.Quote($"ssh-add -q {KeyFile} && exec {mc}")}")}
                         """.Replace("\r", "");

            var commander = new MidnightCommander(home);

            // F4 is mc's own editor: Debian's mc would ask which one to take.
            var (code, stdout, stderr) = await LinuxPeer.RunAsync($"""
                                                                   mkdir -p {home}/.ssh {home}/.config/mc
                                                                   printf '[Midnight-Commander]\nuse_internal_edit=true\n' > {home}/.config/mc/ini
                                                                   printf %s {LinuxPeer.Quote(KnownHosts.Length > 0 ? KnownHosts + "\n" : "")} > {home}/.ssh/known_hosts
                                                                   printf %s {LinuxPeer.Quote(start)} > {home}/start.sh
                                                                   {commander.tmux} new-session -d -s mc -x 160 -y 40 'sh {home}/start.sh'
                                                                   """.Replace("\r", ""),
                                                                  TimeSpan.FromSeconds(30));

            Assert.That(code, Is.Zero, $"tmux: {stdout}{stderr}");

            return commander;

        }

        #endregion


        #region Look(), Until(What, Condition)

        /// <summary>What the terminal shows now.</summary>
        public async Task<Screen> Look()
        {

            var (code, stdout, stderr) = await LinuxPeer.RunAsync($"{tmux} capture-pane -p -t mc", TimeSpan.FromSeconds(30));

            if (code != 0)
                throw new AssertionException($"mc has ended ({stderr.Trim()}). Before that:\n{LastScreen}");

            return LastScreen = new Screen(stdout);

        }

        /// <summary>
        /// Wait until the screen shows what it has to, twice in a row, as mc
        /// draws it piece by piece.
        /// </summary>
        public async Task<Screen> Until(String What, Func<Screen, Boolean> Condition, TimeSpan? Within = null)
        {

            var until = DateTime.UtcNow + (Within ?? Patience);
            var seen  = false;

            while (true)
            {

                var screen = await Look();

                if (Condition(screen))
                {
                    if (seen)
                        return screen;
                    seen = true;
                }
                else
                {
                    seen = false;
                    if (DateTime.UtcNow > until)
                        throw new AssertionException($"mc did not show {What} within {Within ?? Patience}:\n{screen}");
                }

                await Task.Delay(100);

            }

        }

        /// <summary>Wait for a dialog, and return what it says.</summary>
        public async Task<String> UntilDialog(String Title)
            => (await Until($"the dialog '{Title}'", screen => screen.Dialog(Title) is not null)).Dialog(Title)!;

        #endregion

        #region Press(params Keys), Type(Text)

        /// <summary>
        /// Keys, as tmux names them: F5, Enter, Down, C-r, y.
        /// </summary>
        public async Task Press(params String[] Keys)
        {
            var (code, _, stderr) = await LinuxPeer.RunAsync(String.Join(" && sleep 0.1 && ", Keys.Select(key => $"{tmux} send-keys -t mc {key}")), TimeSpan.FromSeconds(30));
            Assert.That(code, Is.Zero, $"send-keys {String.Join(' ', Keys)}: {stderr}");
        }

        public async Task Type(String Text)
        {
            var (code, _, stderr) = await LinuxPeer.RunAsync($"{tmux} send-keys -t mc -l {LinuxPeer.Quote(Text)}", TimeSpan.FromSeconds(30));
            Assert.That(code, Is.Zero, $"send-keys -l '{Text}': {stderr}");
        }

        #endregion

        #region Connected(), Select(Name), Finish(...)

        /// <summary>
        /// Wait until the right panel is at the server.
        /// </summary>
        public Task<Screen> Connected()
            => Until("the server in the right panel", screen => screen.IsIdle && screen.RightPath.Contains('@'));

        /// <summary>
        /// Put the cursor of the left or the right panel, whichever is active,
        /// on an entry.
        /// </summary>
        public async Task Select(String Name)
        {

            await Press("Home");

            for (var i = 0; i < 40; i++)
            {

                var screen = await Look();

                if (screen.Cursor.Left == Name || screen.Cursor.Right == Name)
                    return;

                await Press("Down");

            }

            throw new AssertionException($"mc shows no '{Name}':\n{LastScreen}");

        }

        /// <summary>
        /// Wait until mc is done with what it was told, and return the errors
        /// it showed until then - each acknowledged, and ignored where it asks
        /// what to do, as a person in a hurry does.
        /// </summary>
        public async Task<IReadOnlyList<String>> Finish(TimeSpan? Within = null)
        {

            var errors = new List<String>();

            while (true)
            {

                var screen = await Until("its panels again, or an error", screen => screen.IsIdle || screen.Dialog("Error") is not null, Within);

                if (screen.Dialog("Error") is not String error)
                {
                    foreach (var said in errors)
                        TestContext.Out.WriteLine($"mc: {said.Replace("\n", " | ")}");
                    return errors;
                }

                errors.Add(error);

                if (errors.Count > 30)
                    throw new AssertionException($"mc shows one error after the other:\n{screen}");

                // "[ OK ]", or "[ Ignore ]  [ Ignore all ]  [ Retry ]  [ Abort ]".
                await Press(error.Contains("Ignore") ? "i" : "Enter");
                await Until("something else than this error", now => now.Dialog("Error") != error);

            }

        }

        #endregion

        #region DisposeAsync()

        public async ValueTask DisposeAsync()
        {
            TestContext.Out.WriteLine(LastScreen);
            await LinuxPeer.RunAsync($"{tmux} kill-server", TimeSpan.FromSeconds(30));
        }

        #endregion

    }

}
