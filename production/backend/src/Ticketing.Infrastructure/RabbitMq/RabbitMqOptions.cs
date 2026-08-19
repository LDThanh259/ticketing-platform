namespace Ticketing.Infrastructure.RabbitMq;

/// <summary>
/// Cấu hình RabbitMQ dùng chung cho toàn bộ modules.
/// Section: "RabbitMq".
/// </summary>
public class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    /// <summary>
    /// Bật/tắt kết nối RabbitMQ. Khi false (mặc định), factory trả về null
    /// và publisher/consumer tự graceful-disable.
    /// </summary>
    public bool Enabled { get; set; }

    public string HostName { get; set; } = string.Empty;
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = "guest";
    public string Password { get; set; } = "guest";
    public string VirtualHost { get; set; } = "/";
}
