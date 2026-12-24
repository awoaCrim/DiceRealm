using System.Buffers;
using System.IO.Pipelines;
using System.Text;

namespace DiceRealm.Server.Infrastructure;

// A streamed answer opens with its first words or thoughts as soon as the model is at work. Until then a relay may only have
// queued it, now and then for good, with an acknowledgement and keep-alive comments that look like life; and an answer that
// began may stop halfway without a word. Either is given up early, to be sent again, however long an answer that keeps coming
// may take. It sits inside the request log, which then says why the attempt ended.
public sealed class FirstAnswerHandler(TimeSpan limit, TimeSpan silence) : DelegatingHandler
{
    public static FirstAnswerHandler For(IServiceProvider services)
    {
        var settings = new HarnessProviderSettings(services.GetRequiredService<IConfiguration>());
        return new(settings.FirstAnswer, settings.Silence);
    }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri?.AbsolutePath.EndsWith("/responses", StringComparison.Ordinal) != true) return await base.SendAsync(request, ct);
        using var opening = CancellationTokenSource.CreateLinkedTokenSource(ct); opening.CancelAfter(limit);
        HttpResponseMessage? response = null;
        try
        {
            response = await base.SendAsync(request, opening.Token);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType != "text/event-stream") return response;
            var reader = PipeReader.Create(await response.Content.ReadAsStreamAsync(opening.Token));
            while (true)
            {
                var read = await reader.ReadAsync(opening.Token);
                bool begun = read.IsCompleted || Begun(Encoding.UTF8.GetString(read.Buffer));
                reader.AdvanceTo(read.Buffer.Start, begun ? read.Buffer.Start : read.Buffer.End);
                if (begun) break;
            }
            var content = new StreamContent(new Watched(reader.AsStream(), silence));
            foreach (var header in response.Content.Headers) content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            response.Content = content;
            return response;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            response?.Dispose();
            throw new HttpRequestException($"供应商 {limit.TotalSeconds:0} 秒没有开始回答");
        }
    }
    // Anything but the acknowledgement of the request itself. A line still arriving is judged once its type can be read.
    private static bool Begun(string text)
    {
        string[] lines = text.Split('\n');
        return lines.Where((line, i) => line.StartsWith("data:", StringComparison.Ordinal) && (i < lines.Length - 1 || line.Length >= 60))
            .Select(line => line[..Math.Min(line.Length, 100)])
            .Any(head => !head.Contains("response.created", StringComparison.Ordinal) && !head.Contains("response.in_progress", StringComparison.Ordinal) &&
                !head.Contains("response.queued", StringComparison.Ordinal));
    }
    private sealed class Watched(Stream inner, TimeSpan silence) : Stream
    {
        private long heard = Environment.TickCount64;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct);
            quiet.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(1, silence.TotalMilliseconds - (Environment.TickCount64 - heard))));
            try
            {
                int count = await inner.ReadAsync(buffer, quiet.Token);
                // A keep-alive comment is not the model speaking.
                if (Encoding.UTF8.GetString(buffer.Span[..count]).Split('\n').Any(line => line.Trim() is { Length: > 0 } said && said[0] != ':')) heard = Environment.TickCount64;
                return count;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new HttpRequestException($"供应商回答到一半，{silence.TotalSeconds:0} 秒没有动静");
            }
        }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
