using System.Text;
using Ticketing.Media.Infrastructure.RabbitMq;
using Ticketing.Media.Infrastructure.Workers;
using Xunit;

namespace Ticketing.Media.Tests.Infrastructure;

public sealed class VideoTranscodeWorkerTests
{
    [Fact]
    public void GetDeathCount_FiltersMainQueueEntry()
    {
        var headers = new Dictionary<string, object?>
        {
            ["x-death"] = new List<object>
            {
                new Dictionary<string, object>
                {
                    ["queue"] = Encoding.UTF8.GetBytes(MediaQueues.VideoTranscodeRetry),
                    ["count"] = 10L
                },
                new Dictionary<string, object>
                {
                    ["queue"] = Encoding.UTF8.GetBytes(MediaQueues.VideoTranscode),
                    ["count"] = 3L
                }
            }
        };

        var count = VideoTranscodeWorker.GetDeathCount(headers, MediaQueues.VideoTranscode);

        Assert.Equal(3, count);
    }
}
