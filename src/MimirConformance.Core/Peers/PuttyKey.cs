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
using System.Security.Cryptography;
using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// PuTTY's own format of a private key (.ppk), which psftp, plink and WinSCP
    /// want where OpenSSH has its own. puttygen converts one into the other, but
    /// on Windows only in its window; so it is done here, for an Ed25519 key
    /// without a passphrase, as version 2 of the format, which every PuTTY reads
    /// (PuTTY User Manual, appendix C).
    /// </summary>
    public static class PuttyKey
    {

        private const String Algorithm = "ssh-ed25519";

        #region WriteAsync(OpenSshKeyFile, PpkFile)

        /// <summary>
        /// Write the key of an OpenSSH private key file as a .ppk file.
        /// </summary>
        public static async Task WriteAsync(String OpenSshKeyFile, String PpkFile)
        {

            var armoured    = await File.ReadAllLinesAsync(OpenSshKeyFile);
            var (pub, seed) = Read(Convert.FromBase64String(String.Concat(armoured.Where(line => !line.StartsWith("-----", StringComparison.Ordinal)))));
            var comment     = Path.GetFileName(OpenSshKeyFile) + "@mimir-conformance";

            var publicBlob  = Strings(Encoding.ASCII.GetBytes(Algorithm), pub);
            var privateBlob = Strings(seed);

            var mac         = HMACSHA1.HashData(SHA1.HashData(Encoding.ASCII.GetBytes("putty-private-key-file-mac-key")),
                                                Strings(Encoding.ASCII.GetBytes(Algorithm),
                                                        Encoding.ASCII.GetBytes("none"),
                                                        Encoding.ASCII.GetBytes(comment),
                                                        publicBlob,
                                                        privateBlob));

            var publicLines  = Lines(publicBlob);
            var privateLines = Lines(privateBlob);

            await File.WriteAllLinesAsync(PpkFile, [
                      $"PuTTY-User-Key-File-2: {Algorithm}",
                      "Encryption: none",
                      $"Comment: {comment}",
                      $"Public-Lines: {publicLines.Length}",
                      .. publicLines,
                      $"Private-Lines: {privateLines.Length}",
                      .. privateLines,
                      $"Private-MAC: {Convert.ToHexStringLower(mac)}"
                  ], Encoding.ASCII);

            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(PpkFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        }

        #endregion

        #region (private) Read(Blob)

        /// <summary>
        /// The public key and the seed in "openssh-key-v1" (OpenSSH, PROTOCOL.key).
        /// </summary>
        private static (Byte[] PublicKey, Byte[] Seed) Read(Byte[] Blob)
        {

            var magic  = "openssh-key-v1\0"u8;

            if (!Blob.AsSpan().StartsWith(magic))
                throw new FormatException("This is no private key file of OpenSSH's.");

            var at     = magic.Length;
            var cipher = Encoding.ASCII.GetString(Next(Blob, ref at));

            if (cipher != "none")
                throw new FormatException("This key file has a passphrase.");

            Next(Blob, ref at);                                     // kdfname
            Next(Blob, ref at);                                     // kdfoptions
            at += 4;                                                // the number of keys: 1
            Next(Blob, ref at);                                     // the public key

            var secret = Next(Blob, ref at);

            at = 8;                                                 // checkint, twice
            var type   = Encoding.ASCII.GetString(Next(secret, ref at));

            if (type != Algorithm)
                throw new FormatException($"This is a key for {type}, not {Algorithm}.");

            var pub    = Next(secret, ref at);

            return (pub, Next(secret, ref at)[..32]);

        }

        private static Byte[] Next(Byte[] Blob, ref Int32 At)
        {
            var length = (Int32) BinaryPrimitives.ReadUInt32BigEndian(Blob.AsSpan(At));
            var value  = Blob.AsSpan(At + 4, length).ToArray();
            At += 4 + length;
            return value;
        }

        #endregion

        #region (private) Strings(Values), Lines(Blob)

        /// <summary>Each value as an SSH "string" (RFC 4251 §5), one after the other.</summary>
        private static Byte[] Strings(params Byte[][] Values)
        {

            var blob = new List<Byte>();
            var size = new Byte[4];

            foreach (var value in Values)
            {
                BinaryPrimitives.WriteUInt32BigEndian(size, (UInt32) value.Length);
                blob.AddRange(size);
                blob.AddRange(value);
            }

            return [ .. blob ];

        }

        private static String[] Lines(Byte[] Blob)
            => [ .. Convert.ToBase64String(Blob).Chunk(64).Select(line => new String(line)) ];

        #endregion

    }

}
