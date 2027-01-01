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

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Sftp.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// L2 with sshfs (github.com/libfuse/sshfs): the whole of Mimir mounted in
    /// Linux, and every program works on it that knows nothing of SFTP - cp, sed,
    /// truncate, tar, rsync, git. That is the client that reads and writes in the
    /// middle of a file. Its caches are as they are by default.
    /// <para>
    /// It runs with one thread (-s), so that a test knows when the last CLOSE has
    /// arrived (<see cref="OnTheMount"/>); how it does with several, as it is used
    /// every day, is a test of its own. And it is told whose the files are (uid, gid), as
    /// Mimir names no owner and sshfs makes root of that, which git objects to.
    /// </para>
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithSftp))]
    [Category(TestCategories.WSL)]
    public sealed class SshfsTests(String TargetName) : LinuxSftpClientFixture(TargetName)
    {

        private String Mount   => Work + "/mnt";

        /// <summary>The same once more, with as many threads as sshfs likes.</summary>
        private String Threads => Work + "/threads";

        protected override Task<String?> WhyNotReady()
            => UnlessInLinux("command -v sshfs fusermount3 && test -w /dev/fuse",
                             "sshfs is not installed in Linux, or there is no FUSE - apt install sshfs");

        #region Mounting

        [OneTimeSetUp]
        public async Task MountIt()
        {

            await WriteLinuxFile(Work + "/known_hosts", Encoding.ASCII.GetBytes(await KnownHostsLine() + "\n"));

            await MountAt(Mount, "-s");
            await Linux($"stat -f {Mount} > /dev/null");

        }

        // sshfs goes on in the background, and must not keep this shell's output open.
        // Its ssh would end with this shell, were it not in a session of its own.
        private async Task MountAt(String Where, String Options)
            => await Linux($"""
                         mkdir {Where} &&
                         setsid -w sshfs {Options} -F /dev/null -p {Target.SshPort} -o uid=$(id -u),gid=$(id -g),IdentityFile={await LinuxKey(Alice)},IdentitiesOnly=yes,IdentityAgent=none,BatchMode=yes,UserKnownHostsFile={Work}/known_hosts \
                               alice@{Target.SshHost}:/ {Where} > {Work}/sshfs.log 2>&1 < /dev/null || (cat {Work}/sshfs.log >&2; exit 1)
                         """);

        // Runs before the base class removes the directory the mount is in.
        [OneTimeTearDown]
        public async Task UnmountIt()
        {
            if (Work.Length > 0)
                await LinuxPeer.RunAsync($"for m in {Mount} {Threads}; do mountpoint -q $m && (fusermount3 -u $m 2>/dev/null || fusermount3 -uz $m); done", TimeSpan.FromSeconds(30));
        }

        #endregion

        #region Running commands on it

        private static String Q(String Text)
            => LinuxPeer.Quote(Text);

        /// <summary>
        /// A new folder in /shared, and what its name is on either side.
        /// </summary>
        private async Task<(String Local, String Virtual)> Folder(String Stem)
        {
            var name = Unique(Stem);
            await OnTheMount($"mkdir {Mount}/shared/{name}");
            return ($"{Mount}/shared/{name}", $"/shared/{name}");
        }

        /// <summary>
        /// Commands on the mount, and the server done with all of them. Linux sends
        /// the CLOSE of a file in the background, after the program has closed it -
        /// and has ended, maybe. With one thread in sshfs, and a server that takes
        /// one request after the other, the answer to the last one (statvfs, which
        /// nobody caches) says that every CLOSE before it is done.
        /// </summary>
        private Task<String> OnTheMount(String Script, TimeSpan? Timeout = null)
            => Linux($"{{ {Script}\n}} && stat -f {Mount} > /dev/null", Timeout);

        /// <summary>One command that has to fail, and say so in these words.</summary>
        private static async Task Refused(String Command, String Because)
        {
            var (code, stdout, stderr) = await LinuxPeer.RunAsync("LC_ALL=C; export LC_ALL; " + Command, TimeSpan.FromMinutes(1));
            Assert.That(code,    Is.Not.Zero,             $"{Command}\n{stdout}{stderr}");
            Assert.That(stderr,  Does.Contain(Because),   $"{Command}\n{stdout}{stderr}");
        }

        #endregion


        #region 2. Listing, 3. up and down

        [Test(Description = "PLAN §4.4 L2 step 2: the mounted '/' has alice's home and exactly the mounts she may read; and df knows a size.")]
        public async Task TheMounts_AreThere()
        {

            var names = await Linux($"ls -1 {Mount}");
            Assert.That(names.Split('\n', StringSplitOptions.RemoveEmptyEntries), Is.EquivalentTo(Target.Scenario.VisibleRoot(Alice)));

            Assert.That(Int64.Parse((await Linux($"df -P {Mount}/shared | tail -1 | awk '{{print $2}}'")).Trim()), Is.GreaterThan(0));

        }

        [Test(Description = "PLAN §4.4 L2 step 3: cp of a small, an empty and a 20 MiB file up and back - the same bytes in Linux and over the API.")]
        public async Task Cp_UpAndDown_SameBytes()
        {

            var (local, folder) = await Folder("sshfs-cp");
            var big             = await RandomLinuxFile($"{Work}/big.bin", 20 * 1024 * 1024);

            await OnTheMount($"cp {Work}/big.bin {local}/big.bin && printf 'Hello, Mimir!\\n' > {local}/small.txt && : > {local}/empty.txt && cp {local}/big.bin {Work}/back.bin && cmp {Work}/big.bin {Work}/back.bin");

            Assert.That(SHA256.HashData((await ApiContent(Alice, $"{folder}/big.bin"))!), Is.EqualTo(SHA256.HashData(big)));
            Assert.That(await ApiContent(Alice, $"{folder}/small.txt"),                   Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, $"{folder}/empty.txt"),                   Is.Empty);

        }

        #endregion

        #region In the middle of a file

        [Test(Description = "Mimir README, 'SFTP': a file is written 'in any order, as sshfs writes, or appended to', and one opened to be read and written begins with what is in it: >>, dd conv=notrunc, truncate shorter and longer, sed -i.")]
        public async Task AFile_IsChanged_InItsMiddle()
        {

            var (local, folder) = await Folder("sshfs-edit");

            await OnTheMount($"printf 'one\\n' > {local}/f && printf 'two\\n' >> {local}/f");
            Assert.That(await ApiText(Alice, $"{folder}/f"), Is.EqualTo("one\ntwo\n"), ">>");

            await OnTheMount($"printf 'ONE' | dd of={local}/f conv=notrunc status=none");
            Assert.That(await ApiText(Alice, $"{folder}/f"), Is.EqualTo("ONE\ntwo\n"), "dd conv=notrunc");

            await OnTheMount($"printf 'X' | dd of={local}/f bs=1 seek=10 conv=notrunc status=none");
            Assert.That(await ApiText(Alice, $"{folder}/f"), Is.EqualTo("ONE\ntwo\n\0\0X"), "beyond the end: zeros between");

            await OnTheMount($"truncate -s 5 {local}/f");
            Assert.That(await ApiText(Alice, $"{folder}/f"), Is.EqualTo("ONE\nt"), "truncate, shorter");

            await OnTheMount($"truncate -s 7 {local}/f");
            Assert.That(await ApiText(Alice, $"{folder}/f"), Is.EqualTo("ONE\nt\0\0"), "truncate, longer");

            await OnTheMount($"printf 'red\\ngreen\\n' > {local}/g && sed -i s/green/blue/ {local}/g");
            Assert.That(await ApiText (Alice, $"{folder}/g"), Is.EqualTo("red\nblue\n"), "sed -i");
            Assert.That(await ApiNames(Alice, folder),        Is.EquivalentTo(new[] { "f", "g" }), "and nothing is left over");

        }

        /// <summary>
        /// A thousand random reads, writes, truncations, closes and reopenings
        /// of one file, the same on a local one - after fsx, in short.
        /// </summary>
        private const String RandomAccess = """
                                            import os, random, sys
                                            mine, theirs, seed = sys.argv[1], sys.argv[2], int(sys.argv[3])
                                            r = random.Random(seed)
                                            def both(how): return [os.open(p, how, 0o644) for p in (mine, theirs)]
                                            fds, size, done = both(os.O_RDWR | os.O_CREAT), 0, []
                                            for i in range(1000):
                                                what = r.choice(["write"] * 5 + ["read"] * 5 + ["truncate", "reopen"])
                                                at, n = r.randrange(0, 400000), r.randrange(1, 70000)
                                                done.append((what, at, n))
                                                if what == "write":
                                                    data = r.randbytes(n)
                                                    for fd in fds: os.pwrite(fd, data, at)
                                                elif what == "truncate":
                                                    for fd in fds: os.ftruncate(fd, at)
                                                elif what == "reopen":
                                                    for fd in fds: os.close(fd)
                                                    fds = both(os.O_RDWR)
                                                a, b = ([os.pread(fd, n, at) for fd in fds] if what != "reopen" else [os.fstat(fd).st_size for fd in fds])
                                                if a != b: sys.exit(f"seed {seed}, step {i}: {done[-6:]} - {len(a) if isinstance(a, bytes) else a} against {len(b) if isinstance(b, bytes) else b}")
                                            for fd in fds: os.close(fd)
                                            if open(mine, "rb").read() != open(theirs, "rb").read(): sys.exit(f"seed {seed}: not the same in the end")
                                            """;

        [TestCase(1), TestCase(2), TestCase(3)]
        [Description("PLAN §3.5, fsx in short: a thousand random reads, writes and truncations of one file, closed and opened again in between - at every step what is read is what a local file has.")]
        public async Task RandomAccess_ReadsWhatWasWritten(Int32 Seed)
        {

            var (local, folder) = await Folder("sshfs-random");

            await WriteLinuxFile($"{Work}/random-{Seed}.py", Encoding.UTF8.GetBytes(RandomAccess));
            await OnTheMount($"python3 {Work}/random-{Seed}.py {Work}/random-{Seed}.bin {local}/random.bin {Seed}", TimeSpan.FromMinutes(3));

            Assert.That(await ApiContent(Alice, $"{folder}/random.bin"), Is.EqualTo(await LinuxContent($"{Work}/random-{Seed}.bin")));

        }

        [Test(Description = "Mimir README, 'SFTP': a file 'becomes the file when the client closes it, all of it at once. Until then everybody else reads what it was.'")]
        public async Task AFileBeingWritten_IsWhatItWas_UntilItIsClosed()
        {

            var (local, folder) = await Folder("sshfs-open");
            await ApiPut(Alice, $"{folder}/f.txt", Scenario.SmallText);

            var writing = OnTheMount($"exec 3> {local}/f.txt; printf 'the new one\\n' >&3; sync -d {local}/f.txt; touch {Work}/written; while [ ! -e {Work}/close ]; do sleep 0.1; done; exec 3>&-", TimeSpan.FromMinutes(1));

            try
            {
                await Linux($"for i in $(seq 200); do [ -e {Work}/written ] && exit 0; sleep 0.1; done; exit 1");
                Assert.That(await ApiContent(Alice, $"{folder}/f.txt"), Is.EqualTo(Scenario.SmallText), "written, not closed");
                Assert.That(await ApiNames  (Alice, folder),            Is.EqualTo(new[] { "f.txt" }),  "and nothing else to be seen");
            }
            finally
            {
                await Linux($"touch {Work}/close");
                await writing;
            }

            Assert.That(await ApiText(Alice, $"{folder}/f.txt"), Is.EqualTo("the new one\n"), "closed");

        }

        [Test(Description = "FINDINGS S-4: until the file is closed, everybody else reads what it was (Mimir README, 'SFTP') - but whoever writes it has to find it: on a disk, and over OpenSSH's server, a second open in the same mount sees what the first one wrote, and neither's writes are lost. sshfs sends the CLOSE in the background, so this is also what a program meets that closes a file and opens it again at once.")]
        public async Task AFileBeingWritten_IsThere_ForTheOneWhoWrites()
        {

            var (local, folder) = await Folder("sshfs-twice");

            await WriteLinuxFile($"{Work}/twice.py", Encoding.UTF8.GetBytes("""
                                                                            import os, sys
                                                                            path   = sys.argv[1]
                                                                            first  = os.open(path, os.O_WRONLY | os.O_CREAT, 0o644)
                                                                            os.write(first, b"one\n")
                                                                            os.fsync(first)
                                                                            second = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_APPEND, 0o644)
                                                                            os.write(second, b"two\n")
                                                                            os.close(second)
                                                                            os.close(first)
                                                                            """));

            await OnTheMount($"python3 {Work}/twice.py {local}/f");

            Assert.That(await ApiText(Alice, $"{folder}/f"), Is.EqualTo("one\ntwo\n"), "what both wrote");

        }

        [Test(Description = "FINDINGS S-4, as it was met: sshfs with several threads, where the CLOSE of a file comes after the program has gone on and the next OPEN, RENAME or REMOVE can overtake it. 8 programs at once, each 6 times: a file written, appended to, read, moved and removed - each step finds what the one before it left. Mimir README, 'SFTP': 'sshfs needs this: it sends the close after the program has gone on, and the next program may be faster.'")]
        public async Task OneProgramAfterTheOther_WithSeveralThreads()
        {

            var (_, folder) = await Folder("sshfs-threads");
            await MountAt(Threads, "");

            await WriteLinuxFile($"{Work}/after.sh", Encoding.UTF8.GetBytes("""
                                                                            cd "$1" || exit 1
                                                                            for i in $(seq 6); do
                                                                                f=f$2-$i
                                                                                printf one > $f                    || echo "$f: write"
                                                                                printf two >> $f                   || echo "$f: append"
                                                                                [ "$(cat $f)" = onetwo ]           || echo "$f: read '$(cat $f)'"
                                                                                mv $f $f.moved                     || echo "$f: move"
                                                                                [ "$(cat $f.moved)" = onetwo ]     || echo "$f: read moved '$(cat $f.moved)'"
                                                                                printf three > $f.gone && rm $f.gone || echo "$f: remove"
                                                                            done

                                                                            """));

            var wrong = await Linux($"for n in $(seq 8); do sh {Work}/after.sh {Threads}{folder} $n 2>&1 & done; wait", TimeSpan.FromMinutes(4));

            Assert.That(wrong, Is.Empty);

            // What is there when everything has arrived: sshfs ends with its last CLOSE.
            await Linux($"fusermount3 -u {Threads}");

            var names = Enumerable.Range(1, 8).SelectMany(n => Enumerable.Range(1, 6).Select(i => $"f{n}-{i}.moved")).ToArray();
            Assert.That(await ApiNames(Alice, folder), Is.EquivalentTo(names), "and nothing that was removed has come back");

            foreach (var name in names.Where((_, index) => index % 8 == 0))
                Assert.That(await ApiText(Alice, $"{folder}/{name}"), Is.EqualTo("onetwo"), name);

        }

        #endregion

        #region 4. Move, 5. read only, 6. delete

        [Test(Description = "PLAN §4.4 L2 step 4: mv to another name, over a file that is there, and of a whole folder; the API finds each at its new place only.")]
        public async Task Mv_WithinAMount()
        {

            var (local, folder) = await Folder("sshfs-mv");

            await OnTheMount($"cd {local} && echo a > a && echo b > b && mkdir -p tree/deep && echo c > tree/deep/c && mv a a2 && mv a2 b && mv tree tree2");

            Assert.That(await ApiNames(Alice, folder),                   Is.EquivalentTo(new[] { "b", "tree2" }));
            Assert.That(await ApiText (Alice, $"{folder}/b"),            Is.EqualTo("a\n"), "replaced in one step");
            Assert.That(await ApiText (Alice, $"{folder}/tree2/deep/c"), Is.EqualTo("c\n"));

        }

        [Test(Description = "Mimir README, 'SFTP': 'A move into another mount is refused, as everywhere'. SFTP version 3 has no code that says why, so mv does not copy, as it does between two disks; nothing is lost.")]
        public async Task Mv_AcrossMounts_LosesNothing()
        {

            var (local, folder) = await Folder("sshfs-across");
            await ApiPut(Alice, $"{folder}/f.txt", Scenario.SmallText);

            await Refused($"mv {local}/f.txt {Mount}/home/sshfs-across.txt", "Operation not permitted");

            Assert.That(await ApiContent(Alice, $"{folder}/f.txt"),        Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiNames  (Alice, "/home"),                  Does.Not.Contain("sshfs-across.txt"));

        }

        [Test(Description = "PLAN §4.4 L2 step 5: whatever would change /readonly is 'Permission denied', and changes nothing; so is what bob locked over WebDAV.")]
        public async Task ReadOnly_AndLocked_AreRefused()
        {

            foreach (var command in new[] { $"echo x > {Mount}/readonly/new.txt", $"echo x >> {Mount}/readonly/readme.txt", $"mkdir {Mount}/readonly/new", $"rm -f {Mount}/readonly/readme.txt", $"touch {Mount}/readonly/readme.txt" })
                await Refused(command, "ermission denied");

            Assert.That(await ApiNames  (Alice, "/readonly"),            Is.EqualTo(new[] { "readme.txt" }));
            Assert.That(await ApiContent(Alice, "/readonly/readme.txt"), Is.EqualTo(Scenario.SmallText));

            var (local, folder) = await Folder("sshfs-locked");
            await ApiPut(Bob, $"{folder}/f.txt", Scenario.SmallText);

            using (var bob = Target.Basic(Bob))
                await bob.Lock($"{folder}/f.txt");

            foreach (var command in new[] { $"echo x > {local}/f.txt", $"rm -f {local}/f.txt", $"mv {local}/f.txt {local}/g.txt" })
                await Refused(command, "ermission denied");

            Assert.That(await ApiContent(Alice, $"{folder}/f.txt"), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "PLAN §4.4 L2 step 6: rmdir refuses a folder that is not empty; rm -r takes it and all that is in it.")]
        public async Task Rmdir_AndRm()
        {

            var (local, folder) = await Folder("sshfs-rm");
            await OnTheMount($"cd {local} && mkdir -p full/a/b empty && echo x > full/a/b/x && echo y > y");

            Assert.That((await LinuxPeer.RunAsync($"rmdir {local}/full", TimeSpan.FromSeconds(30))).ExitCode, Is.Not.Zero);
            Assert.That(await ApiText(Alice, $"{folder}/full/a/b/x"), Is.EqualTo("x\n"));

            await OnTheMount($"cd {local} && rmdir empty && rm y && rm -r full");
            Assert.That(await ApiNames(Alice, folder), Is.Empty);

        }

        #endregion

        #region 7. Time of change, links, 8. names

        [Test(Description = "PLAN §4.4 L2 step 7: touch -d and cp -p set the time of change; chmod seems to work and changes nothing; links are refused (Mimir README, 'SFTP').")]
        public async Task TimeOfChange_ModeAndLinks()
        {

            var (local, folder) = await Folder("sshfs-times");

            await OnTheMount($"cd {local} && echo x > f && touch -d @{Then.ToUnixTimeSeconds()} f && cp -p f g && chmod 600 g && chmod 777 g");

            Assert.That(await ApiModified(Alice, $"{folder}/f"),        Is.EqualTo(Then));
            Assert.That(await ApiModified(Alice, $"{folder}/g"),        Is.EqualTo(Then));
            Assert.That((await Linux($"stat -c %a {local}/f")).Trim(),  Is.EqualTo("644"));

            Assert.That((await LinuxPeer.RunAsync($"ln -s f {local}/symbolic", TimeSpan.FromSeconds(30))).ExitCode, Is.Not.Zero);
            Assert.That((await LinuxPeer.RunAsync($"ln {local}/f {local}/hard", TimeSpan.FromSeconds(30))).ExitCode, Is.Not.Zero);
            Assert.That(await ApiNames(Alice, folder), Is.EquivalentTo(new[] { "f", "g" }));

        }

        [Test(Description = "PLAN §4.4 L2 step 8: names beyond ASCII and with characters that mean something elsewhere are made, listed and read back.")]
        public async Task Names_RoundTrip()
        {

            var (local, folder) = await Folder("sshfs-names");
            var names           = new[] { "ärger.txt", "with space.txt", "日本語.txt", "plus+and&amp.txt", "emoji-🦊.txt", "100%.txt", "copy%20of.txt", "brackets[1].txt", "it's.txt", "#hash.txt", ".hidden" };

            foreach (var name in names)
                await LinuxFile($"{local}/{name}", Encoding.UTF8.GetBytes(name));

            var listed = await OnTheMount($"ls -1A {local}");

            Assert.That(listed.Split('\n', StringSplitOptions.RemoveEmptyEntries), Is.EquivalentTo(names));
            Assert.That(await ApiNames(Alice, folder),                             Is.EquivalentTo(names));

            foreach (var name in names)
                Assert.That(await LinuxContent($"{local}/{name}"), Is.EqualTo(Encoding.UTF8.GetBytes(name)), name);

        }

        [Test(Description = "FINDINGS S-3: a name that is no UTF-8 - a file from an old disk, in Latin-1 - is refused, as over HTTP (400 InvalidPath), and not stored under another name: two such files must not become one.")]
        public async Task NamesThatAreNoUtf8_AreRefused_NotChanged()
        {

            var (local, folder) = await Folder("sshfs-latin1");

            var (_, _, said)    = await LinuxPeer.RunAsync($"cd {local}; echo one > \"$(printf 'na\\376me')\"; echo two > \"$(printf 'na\\377me')\"; stat -f . > /dev/null", TimeSpan.FromSeconds(30));

            Assert.That(await ApiNames(Alice, folder), Is.Empty, "nothing under another name");
            Assert.That(said,                          Is.Not.Empty, "and the client was told");

        }

        #endregion

        #region 10. Unavailable

        [Test(Description = "PLAN §4.4 L2 step 10: /unavailable - its disk is not there - fails at once, and is not listed as an empty folder; the rest of the mount goes on.")]
        public async Task Unavailable_IsNoEmptyFolder()
        {

            var watch           = Stopwatch.StartNew();
            var (code, _, _)    = await LinuxPeer.RunAsync($"ls {Mount}/unavailable", TimeSpan.FromMinutes(1));

            Assert.That(code,           Is.Not.Zero);
            Assert.That(watch.Elapsed,  Is.LessThan(TimeSpan.FromSeconds(30)));

            await OnTheMount($"cat {Mount}/shared/small.txt");

        }

        #endregion

        #region Programs at work

        [Test(Description = "PLAN §3.5: tar unpacks a tree of 300 files into the mount and packs it again, and rsync -rt copies it and then finds nothing more to do.")]
        public async Task Tar_AndRsync()
        {

            if (await UnlessInLinux("command -v tar rsync", "rsync is not installed in Linux") is String why)
                Assert.Ignore(why);

            var (local, folder) = await Folder("sshfs-tar");
            var tree            = $"{Work}/tree";

            await OnTheMount($"""
                         mkdir {tree} && cd {tree} &&
                         for d in 1 2 3 4 5 6; do mkdir -p d$d/e; for i in $(seq 25); do echo "$d $i" > d$d/f$i; head -c $((i * 500)) /dev/urandom > d$d/e/g$i; done; done &&
                         tar -cf ../tree.tar . && mkdir {local}/tar {local}/rsync &&
                         tar -C {local}/tar -xf ../tree.tar && diff -r . {local}/tar &&
                         tar -C {local}/tar -cf ../again.tar . && mkdir ../again && tar -C ../again -xf ../again.tar && diff -r . ../again &&
                         rsync -rt ./ {local}/rsync/ && diff -r . {local}/rsync
                         """, TimeSpan.FromMinutes(4));

            Assert.That(await Linux($"rsync -rt --itemize-changes {tree}/ {local}/rsync/"), Is.Empty, "nothing more to do");
            Assert.That(await ApiNames(Alice, $"{folder}/tar/d1/e"),                        Has.Count.EqualTo(25));

        }

        [Test(Description = "PLAN §3.5: a git repository in the mount - init, two commits, gc, fsck - and a clone of it on the local disk.")]
        public async Task Git()
        {

            if (await UnlessInLinux("command -v git", "git is not installed in Linux") is String why)
                Assert.Ignore(why);

            var (local, _) = await Folder("sshfs-git");

            await OnTheMount($"""
                         export HOME={Work} GIT_CONFIG_NOSYSTEM=1 GIT_AUTHOR_NAME=alice GIT_AUTHOR_EMAIL=alice@example.org GIT_COMMITTER_NAME=alice GIT_COMMITTER_EMAIL=alice@example.org &&
                         cd {local} && git init -q . &&
                         for i in $(seq 30); do echo "file $i" > f$i; done && git add . && git commit -qm one &&
                         echo changed > f1 && git rm -q f2 && git commit -qam two && git gc -q && git fsck --strict && git status --porcelain > {Work}/status && [ ! -s {Work}/status ] &&
                         git clone -q {local} {Work}/clone && cd {Work}/clone && [ "$(git log --oneline | wc -l)" = 2 ] && [ "$(cat f1)" = changed ] && [ ! -e f2 ]
                         """, TimeSpan.FromMinutes(4));

        }

        #endregion

    }

}
