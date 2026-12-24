using System.Buffers;
using System.IO.Pipelines;
using System.Text;

namespace DiceRealm.Server.Infrastructure;

// A streamed answer opens with its first event as soon as the model has the request; until then a relay only queues it, now and
// then for good, with keep-alive comments that look like life. Such a request is given up early, to be sent again, however
// long an answer that did begin may take. It sits inside the request log, which then says why the attempt ended.
public sealed class FirstAnswerHandler(TimeSpan limit) : DelegatingHandler
{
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
                bool begun = read.IsCompleted || Encoding.UTF8.GetString(read.Buffer).Contains("data:", StringComparison.Ordinal);
                reader.AdvanceTo(read.Buffer.Start, begun ? read.Buffer.Start : read.Buffer.End);
                if (begun) break;
            }
            var content = new StreamContent(reader.AsStream());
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
}
