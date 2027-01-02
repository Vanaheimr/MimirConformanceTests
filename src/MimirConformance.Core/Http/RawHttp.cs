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

using System.Net;
using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// The head of an HTTP/1.1 response read off a raw connection.
    /// </summary>
    public sealed record RawResponse(Int32                                  StatusCode,
                                     String                                 StatusLine,
                                     IReadOnlyList<KeyValuePair<String, String>>  Headers)
    {

        public String? Header(String Name)
            => Headers.FirstOrDefault(header => header.Key.Equals(Name, StringComparison.OrdinalIgnoreCase)).Value;

    }


    /// <summary>
    /// HTTP/1.1 written byte by byte (RFC 9112), for what HttpClient will not
    /// send as it is written.
    /// </summary>
    public static class RawHttp
    {

        /// <summary>
        /// Send one request head - and optionally the first bytes of a body -
        /// and read the response head. From the loopback address given, where
        /// the server is to see another client.
        /// </summary>
        public static async Task<RawResponse> Exchange(IMimirTarget       Target,
                                                       String             RequestHead,
                                                       Byte[]?            Body               = null,
                                                       Boolean            CloseAfterSending  = false,
                                                       CancellationToken  CancellationToken  = default,
                                                       IPAddress?         From               = null)
        {

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));

            await using var stream = await Target.ConnectAsync(timeout.Token, From);

            await stream.WriteAsync(Encoding.UTF8.GetBytes(RequestHead), timeout.Token);

            if (Body is not null)
                await stream.WriteAsync(Body, timeout.Token);

            await stream.FlushAsync(timeout.Token);

            if (CloseAfterSending)
                return new RawResponse(0, "", [ ]);

            return await ReadHead(stream, timeout.Token);

        }

        /// <summary>
        /// A request head with Host, the given extra lines and a closing CRLF.
        /// </summary>
        public static String Head(IMimirTarget Target, String Method, String RequestTarget, params String[] Lines)
        {

            var head = new StringBuilder();

            head.Append(Method).Append(' ').Append(RequestTarget).Append(" HTTP/1.1\r\n");
            head.Append("Host: ").Append(Target.HttpBase.Authority).Append("\r\n");

            foreach (var line in Lines)
                head.Append(line).Append("\r\n");

            head.Append("\r\n");

            return head.ToString();

        }

        private static async Task<RawResponse> ReadHead(Stream Stream, CancellationToken CancellationToken)
        {

            var buffer = new List<Byte>();
            var one    = new Byte[1];

            while (true)
            {

                var read = await Stream.ReadAsync(one, CancellationToken);
                if (read == 0)
                    break;

                buffer.Add(one[0]);

                var n = buffer.Count;
                if (n >= 4 && buffer[n - 4] == '\r' && buffer[n - 3] == '\n' && buffer[n - 2] == '\r' && buffer[n - 1] == '\n')
                    break;

                if (n > 65536)
                    throw new InvalidDataException("A response head of more than 64 KiB.");

            }

            var lines   = Encoding.Latin1.GetString(buffer.ToArray()).Split("\r\n");
            var status  = lines[0];
            var parts   = status.Split(' ', 3);

            if (parts.Length < 2 || !Int32.TryParse(parts[1], out var code))
                throw new InvalidDataException($"No HTTP status line: '{status}'.");

            var headers = lines.Skip(1).
                                Where (line => line.Contains(':')).
                                Select(line => new KeyValuePair<String, String>(line[..line.IndexOf(':')].Trim(), line[(line.IndexOf(':') + 1)..].Trim())).
                                ToArray();

            return new RawResponse(code, status, headers);

        }

    }

}
