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

using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// How an SFTP server ended a request (draft-ietf-secsh-filexfer-02, section 7).
    /// </summary>
    public enum SftpStatus : UInt32
    {
        Ok                = 0,
        Eof               = 1,
        NoSuchFile        = 2,
        PermissionDenied  = 3,
        Failure           = 4,
        BadMessage        = 5,
        OpUnsupported     = 8
    }

    /// <summary>
    /// How to open a file (section 6.3).
    /// </summary>
    [Flags]
    public enum SftpOpen : UInt32
    {
        Read      = 0x01,
        Write     = 0x02,
        Append    = 0x04,
        Create    = 0x08,
        Truncate  = 0x10,
        Exclusive = 0x20
    }

    /// <summary>
    /// SFTP version 3 written request by request, for what no client does when
    /// asked to: two handles on one file, a rename before the CLOSE. The
    /// connection is OpenSSH's ("ssh -s ... sftp"), as for its own sftp.
    /// </summary>
    public sealed class RawSftp : IAsyncDisposable
    {

        #region Data

        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

        private readonly Process       process;
        private readonly Task<String>  stderr;
        private UInt32                 lastId;

        #endregion

        #region Connecting

        private RawSftp(IMimirSshTarget Target, String Login)
        {

            var start = new ProcessStartInfo(OpenSsh.Ssh) {
                            UseShellExecute         = false,
                            RedirectStandardInput   = true,
                            RedirectStandardOutput  = true,
                            RedirectStandardError   = true
                        };

            foreach (var argument in OpenSsh.Arguments(Target.SshPort, Login, Target.KeyFileOf(Login), Target.KnownHostsFile))
                start.ArgumentList.Add(argument);

            start.ArgumentList.Add("-s");
            start.ArgumentList.Add("127.0.0.1");
            start.ArgumentList.Add("sftp");

            process = Process.Start(start)!;
            stderr  = process.StandardError.ReadToEndAsync();

        }

        /// <summary>
        /// A session of this login, once the server has said that it speaks version 3.
        /// </summary>
        public static async Task<RawSftp> Connect(IMimirSshTarget Target, String Login)
        {

            var sftp = new RawSftp(Target, Login);

            try
            {

                await sftp.Send([ 1, 0, 0, 0, 3 ]);                                   // SSH_FXP_INIT
                var version = await sftp.Receive();

                if (version[0] != 2 || BinaryPrimitives.ReadUInt32BigEndian(version.AsSpan(1)) != 3)
                    throw new InvalidDataException($"No SSH_FXP_VERSION 3: {Convert.ToHexString(version)}");

                return sftp;

            }
            catch
            {
                await sftp.DisposeAsync();
                throw;
            }

        }

        public async ValueTask DisposeAsync()
        {

            try { process.StandardInput.Close(); } catch (IOException) { }

            try
            {
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            }
            catch (TimeoutException)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                await process.WaitForExitAsync();
            }

            process.Dispose();

        }

        #endregion

        #region On the wire

        private async Task Send(Byte[] Packet)
        {

            var bytes = new Byte[4 + Packet.Length];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, (UInt32) Packet.Length);
            Packet.CopyTo(bytes, 4);

            await process.StandardInput.BaseStream.WriteAsync(bytes);
            await process.StandardInput.BaseStream.FlushAsync();

        }

        private async Task<Byte[]> Receive()
        {

            using var timeout = new CancellationTokenSource(Patience);

            try
            {

                var stream = process.StandardOutput.BaseStream;
                var length = new Byte[4];
                await stream.ReadExactlyAsync(length, timeout.Token).AsTask().WaitAsync(timeout.Token);

                var packet = new Byte[BinaryPrimitives.ReadUInt32BigEndian(length)];
                await stream.ReadExactlyAsync(packet, timeout.Token).AsTask().WaitAsync(timeout.Token);
                return packet;

            }
            catch (EndOfStreamException)
            {
                throw new IOException($"The SFTP session ended: {await stderr}");
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException($"No answer over SFTP within {Patience}.");
            }

        }

        /// <summary>
        /// One request, and the packet that answers it - behind its type and id.
        /// </summary>
        private async Task<(Byte Type, Byte[] Body)> Ask(Byte Type, params Object[] Fields)
        {

            var id      = ++lastId;
            var packet  = new List<Byte> { Type };
            var number  = new Byte[8];

            void UInt32Field(UInt32 Value) { BinaryPrimitives.WriteUInt32BigEndian(number, Value); packet.AddRange(number.AsSpan(0, 4)); }

            UInt32Field(id);

            foreach (var field in Fields)
                switch (field)
                {

                    case UInt32 value:
                        UInt32Field(value);
                        break;

                    case UInt64 value:
                        BinaryPrimitives.WriteUInt64BigEndian(number, value);
                        packet.AddRange(number);
                        break;

                    default:
                        var bytes = field as Byte[] ?? Encoding.UTF8.GetBytes((String) field);
                        UInt32Field((UInt32) bytes.Length);
                        packet.AddRange(bytes);
                        break;

                }

            await Send([ .. packet ]);

            var answer = await Receive();

            if (BinaryPrimitives.ReadUInt32BigEndian(answer.AsSpan(1)) != id)
                throw new InvalidDataException($"The answer to another request than {id}: {Convert.ToHexString(answer)}");

            return (answer[0], answer[5..]);

        }

        private async Task<SftpStatus> AskForStatus(Byte Type, params Object[] Fields)
            => Status(await Ask(Type, Fields));

        private static SftpStatus Status((Byte Type, Byte[] Body) Answer)
            => Answer.Type == 101
                   ? (SftpStatus) BinaryPrimitives.ReadUInt32BigEndian(Answer.Body)
                   : throw new InvalidDataException($"No SSH_FXP_STATUS, but {Answer.Type}.");

        private static Byte[] Bytes(Byte[] Body, ref Int32 Offset)
        {
            var length  = (Int32) BinaryPrimitives.ReadUInt32BigEndian(Body.AsSpan(Offset));
            var bytes   = Body.AsSpan(Offset + 4, length).ToArray();
            Offset     += 4 + length;
            return bytes;
        }

        /// <summary>The size in a file's attributes, and where they end (section 5).</summary>
        private static UInt64? Size(Byte[] Body, ref Int32 Offset)
        {

            var flags  = BinaryPrimitives.ReadUInt32BigEndian(Body.AsSpan(Offset));
            Offset    += 4;
            UInt64? size = null;

            if ((flags & 1) != 0) { size = BinaryPrimitives.ReadUInt64BigEndian(Body.AsSpan(Offset)); Offset += 8; }
            if ((flags & 2) != 0) Offset += 8;
            if ((flags & 4) != 0) Offset += 4;
            if ((flags & 8) != 0) Offset += 8;

            if ((flags & 0x80000000) != 0)
            {
                var count  = BinaryPrimitives.ReadUInt32BigEndian(Body.AsSpan(Offset));
                Offset    += 4;
                for (var i = 0; i < 2 * count; i++)
                    Bytes(Body, ref Offset);
            }

            return size;

        }

        #endregion


        #region Requests

        /// <summary>A handle, or why there is none.</summary>
        public async Task<(SftpStatus Status, Byte[] Handle)> Open(String Path, SftpOpen How)
        {

            var answer = await Ask(3, Path, (UInt32) How, 0U);
            var offset = 0;

            return answer.Type == 102
                       ? (SftpStatus.Ok, Bytes(answer.Body, ref offset))
                       : (Status(answer), [ ]);

        }

        public Task<SftpStatus> Close(Byte[] Handle)
            => AskForStatus(4, Handle);

        public Task<SftpStatus> Write(Byte[] Handle, UInt64 Offset, String Text)
            => AskForStatus(6, Handle, Offset, Encoding.UTF8.GetBytes(Text));

        public Task<SftpStatus> Remove(String Path)
            => AskForStatus(13, Path);

        public Task<SftpStatus> MakeDirectory(String Path)
            => AskForStatus(14, Path, 0U);

        public Task<SftpStatus> Rename(String From, String To)
            => AskForStatus(18, From, To);

        /// <summary>posix-rename@openssh.com, which replaces what is there.</summary>
        public Task<SftpStatus> PosixRename(String From, String To)
            => AskForStatus(200, "posix-rename@openssh.com", From, To);

        /// <summary>A file's size, or why it has none.</summary>
        public async Task<(SftpStatus Status, UInt64? Size)> Stat(String Path)
        {

            var answer = await Ask(17, Path);
            var offset = 0;

            return answer.Type == 105
                       ? (SftpStatus.Ok, Size(answer.Body, ref offset))
                       : (Status(answer), null);

        }

        /// <summary>The names in a directory, without "." and "..", and the size of each.</summary>
        public async Task<IReadOnlyDictionary<String, UInt64?>> List(String Path)
        {

            var opened = await Ask(11, Path);
            var offset = 0;

            if (opened.Type != 102)
                throw new IOException($"OPENDIR {Path}: {Status(opened)}");

            var handle = Bytes(opened.Body, ref offset);
            var names  = new Dictionary<String, UInt64?>();

            while (true)
            {

                var answer = await Ask(12, handle);

                if (answer.Type != 104)
                {
                    if (Status(answer) != SftpStatus.Eof)
                        throw new IOException($"READDIR {Path}: {Status(answer)}");
                    break;
                }

                var count = BinaryPrimitives.ReadUInt32BigEndian(answer.Body);
                offset    = 4;

                for (var i = 0; i < count; i++)
                {
                    var name = Encoding.UTF8.GetString(Bytes(answer.Body, ref offset));
                    Bytes(answer.Body, ref offset);                                    // the long name
                    var size = Size(answer.Body, ref offset);
                    if (name is not "." and not "..")
                        names.Add(name, size);
                }

            }

            await Close(handle);
            return names;

        }

        /// <summary>A file of up to 32 KiB, read over a handle of its own; or null where it cannot be opened.</summary>
        public async Task<String?> Content(String Path)
        {

            var (status, handle) = await Open(Path, SftpOpen.Read);
            if (status != SftpStatus.Ok)
                return null;

            var answer = await Ask(5, handle, 0UL, 32768U);
            var offset = 0;
            var text   = answer.Type == 103          ? Encoding.UTF8.GetString(Bytes(answer.Body, ref offset)) :
                         Status(answer) == SftpStatus.Eof ? ""
                                                     : throw new IOException($"READ {Path}: {Status(answer)}");

            await Close(handle);
            return text;

        }

        #endregion

    }

}
