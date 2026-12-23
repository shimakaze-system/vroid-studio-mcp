using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace VroidStudioMcp;

public sealed class McpHttpRequest
{
    public string Method { get; set; }
    public string RawTarget { get; set; }
    public string Path { get; set; }
    public string HttpVersion { get; set; }
    public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string GetHeader(string name) =>
        Headers.TryGetValue(name, out var val) ? val : null;
}

/// <summary>
/// Pure-C# HTTP/1.1 request/response framing over a raw <see cref="Stream"/> so the MCP server
/// avoids Wine's HttpListener/httpapi.dll stall while staying unit-testable offline.
/// </summary>
public static class McpHttpFraming
{
    public const int MaxHeaderBytes = 64 * 1024;
    private static readonly byte[] ContinueBytes = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");

    public sealed class BufferedByteReader
    {
        private readonly Stream _stream;
        private readonly byte[] _buf = new byte[8192];
        private int _pos;
        private int _len;

        public BufferedByteReader(Stream stream)
        {
            _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        }

        public int ReadByte()
        {
            if (_pos >= _len)
            {
                _pos = 0;
                _len = _stream.Read(_buf, 0, _buf.Length);
                if (_len <= 0) return -1;
            }
            return _buf[_pos++];
        }

        public bool TryReadLine(int maxBytes, out string line, out bool eofAtStart, out bool tooLong)
        {
            line = null;
            eofAtStart = false;
            tooLong = false;
            var ms = new MemoryStream();
            while (true)
            {
                int b = ReadByte();
                if (b < 0)
                {
                    if (ms.Length == 0) { eofAtStart = true; return false; }
                    break;
                }
                if (b == '\n') break;
                if (ms.Length >= maxBytes) { tooLong = true; return false; }
                ms.WriteByte((byte)b);
            }
            var arr = ms.ToArray();
            int len = arr.Length;
            if (len > 0 && arr[len - 1] == '\r') len--;
            line = Encoding.ASCII.GetString(arr, 0, len);
            return true;
        }

        public byte[] ReadExact(int count)
        {
            var dst = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                if (_pos < _len)
                {
                    int take = Math.Min(_len - _pos, count - offset);
                    Buffer.BlockCopy(_buf, _pos, dst, offset, take);
                    _pos += take;
                    offset += take;
                }
                else
                {
                    int n = _stream.Read(dst, offset, count - offset);
                    if (n <= 0) return null;
                    offset += n;
                }
            }
            return dst;
        }
    }

    public static string ExtractPath(string rawTarget)
    {
        if (string.IsNullOrEmpty(rawTarget)) return "/";
        string target = rawTarget;
        if ((target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
             target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) &&
            Uri.TryCreate(target, UriKind.Absolute, out var uri))
        {
            return uri.AbsolutePath;
        }
        int q = target.IndexOf('?');
        if (q >= 0) target = target.Substring(0, q);
        int h = target.IndexOf('#');
        if (h >= 0) target = target.Substring(0, h);
        return target;
    }

    public static bool TryReadHeaders(BufferedByteReader reader, out McpHttpRequest request, out int errorStatus)
    {
        request = null;
        errorStatus = 0;

        if (!reader.TryReadLine(MaxHeaderBytes, out var reqLine, out var eof, out var tooLong))
        {
            errorStatus = tooLong ? 431 : (eof ? 0 : 400);
            return false;
        }

        int totalHeaderBytes = reqLine.Length + 2;
        var sp1 = reqLine.IndexOf(' ');
        var sp2 = sp1 >= 0 ? reqLine.IndexOf(' ', sp1 + 1) : -1;
        if (sp1 <= 0 || sp2 <= sp1 + 1 || sp2 + 1 >= reqLine.Length)
        {
            errorStatus = 400;
            return false;
        }

        var method = reqLine.Substring(0, sp1);
        var rawTarget = reqLine.Substring(sp1 + 1, sp2 - sp1 - 1);
        var version = reqLine.Substring(sp2 + 1).Trim();
        if (!version.StartsWith("HTTP/1.", StringComparison.Ordinal))
        {
            errorStatus = 400;
            return false;
        }

        var req = new McpHttpRequest
        {
            Method = method,
            RawTarget = rawTarget,
            Path = ExtractPath(rawTarget),
            HttpVersion = version,
        };

        while (true)
        {
            int remaining = MaxHeaderBytes - totalHeaderBytes;
            if (remaining <= 0) { errorStatus = 431; return false; }

            if (!reader.TryReadLine(remaining, out var line, out _, out var hdrTooLong))
            {
                errorStatus = hdrTooLong ? 431 : 400;
                return false;
            }
            totalHeaderBytes += line.Length + 2;
            if (totalHeaderBytes > MaxHeaderBytes) { errorStatus = 431; return false; }

            if (line.Length == 0) break;

            int colon = line.IndexOf(':');
            if (colon <= 0) { errorStatus = 400; return false; }
            var key = line.Substring(0, colon).Trim();
            var val = line.Substring(colon + 1).Trim();
            if (key.Length == 0) { errorStatus = 400; return false; }

            if (req.Headers.TryGetValue(key, out var existing))
                req.Headers[key] = existing + ", " + val;
            else
                req.Headers[key] = val;
        }

        request = req;
        return true;
    }

    public static bool TryReadBody(
        BufferedByteReader reader, Stream responseStream, McpHttpRequest request,
        int maxBodyBytes, out string body, out int errorStatus)
    {
        body = null;
        errorStatus = 0;

        var te = request.GetHeader("Transfer-Encoding");
        bool isChunked = !string.IsNullOrEmpty(te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase);
        var clRaw = request.GetHeader("Content-Length");
        long contentLength = -1;

        if (!isChunked && !string.IsNullOrEmpty(clRaw))
        {
            var first = clRaw.Split(',')[0].Trim();
            if (!long.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out contentLength) || contentLength < 0)
            {
                errorStatus = 400;
                return false;
            }
            if (contentLength > maxBodyBytes)
            {
                errorStatus = 413;
                return false;
            }
        }

        var expect = request.GetHeader("Expect");
        if (responseStream != null && !string.IsNullOrEmpty(expect) &&
            expect.Contains("100-continue", StringComparison.OrdinalIgnoreCase))
        {
            responseStream.Write(ContinueBytes, 0, ContinueBytes.Length);
            responseStream.Flush();
        }

        byte[] raw;
        if (isChunked)
        {
            raw = ReadChunked(reader, maxBodyBytes, out errorStatus);
            if (raw == null) return false;
        }
        else if (contentLength > 0)
        {
            raw = reader.ReadExact((int)contentLength);
            if (raw == null) { errorStatus = 400; return false; }
        }
        else
        {
            body = "";
            return true;
        }

        body = DecodeUtf8StripBom(raw);
        return true;
    }

    private static byte[] ReadChunked(BufferedByteReader reader, int maxBodyBytes, out int errorStatus)
    {
        errorStatus = 0;
        using var ms = new MemoryStream();
        long total = 0;
        while (true)
        {
            if (!reader.TryReadLine(4096, out var sizeLine, out _, out _))
            { errorStatus = 400; return null; }

            int semi = sizeLine.IndexOf(';');
            var hex = (semi >= 0 ? sizeLine.Substring(0, semi) : sizeLine).Trim();
            if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var chunkLen) || chunkLen < 0)
            { errorStatus = 400; return null; }

            if (chunkLen == 0)
            {
                // Drain optional trailer headers until empty line.
                while (true)
                {
                    if (!reader.TryReadLine(4096, out var trailer, out _, out _)) break;
                    if (trailer.Length == 0) break;
                }
                return ms.ToArray();
            }

            total += chunkLen;
            if (total > maxBodyBytes) { errorStatus = 413; return null; }

            var data = reader.ReadExact(chunkLen);
            if (data == null) { errorStatus = 400; return null; }
            ms.Write(data, 0, data.Length);

            if (!reader.TryReadLine(16, out var term, out _, out _) || term.Length != 0)
            { errorStatus = 400; return null; }
        }
    }

    private static string DecodeUtf8StripBom(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        return Encoding.UTF8.GetString(bytes);
    }

    public static void WriteResponse(
        Stream stream, int statusCode, string contentType, byte[] body,
        IDictionary<string, string> extraHeaders = null)
    {
        int len = body?.Length ?? 0;
        var sb = new StringBuilder(256);
        sb.Append("HTTP/1.1 ").Append(statusCode).Append(' ').Append(ReasonPhrase(statusCode)).Append("\r\n");
        if (!string.IsNullOrEmpty(contentType))
            sb.Append("Content-Type: ").Append(SanitizeHeaderValue(contentType)).Append("\r\n");
        sb.Append("Content-Length: ").Append(len.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        sb.Append("Connection: close\r\n");
        if (extraHeaders != null)
        {
            foreach (var kv in extraHeaders)
            {
                if (string.IsNullOrEmpty(kv.Key) || kv.Value == null) continue;
                sb.Append(SanitizeHeaderValue(kv.Key)).Append(": ").Append(SanitizeHeaderValue(kv.Value)).Append("\r\n");
            }
        }
        sb.Append("\r\n");

        var headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
        stream.Write(headerBytes, 0, headerBytes.Length);
        if (len > 0) stream.Write(body, 0, len);
        stream.Flush();
    }

    private static string SanitizeHeaderValue(string s) =>
        s.Replace("\r", "").Replace("\n", "");

    private static string ReasonPhrase(int code) => code switch
    {
        100 => "Continue",
        200 => "OK",
        202 => "Accepted",
        204 => "No Content",
        400 => "Bad Request",
        403 => "Forbidden",
        404 => "Not Found",
        405 => "Method Not Allowed",
        413 => "Payload Too Large",
        431 => "Request Header Fields Too Large",
        500 => "Internal Server Error",
        _ => "Status",
    };
}
