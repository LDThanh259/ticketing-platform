namespace Ticketing.Notification.Domain.Entities;

/// <summary>
/// Thông tin người dùng được đồng bộ từ Identity Module (mirror table)
/// để gửi Email/SMS mà không cần truy vấn xuyên module.
/// </summary>
public class NotificationUser
{
    public Guid Id { get; private set; }
    public string? Email { get; private set; }
    public string? PhoneNumber { get; private set; }
    public string? Username { get; private set; }

    private NotificationUser() { }

    public NotificationUser(Guid id, string? email, string? phoneNumber, string? username)
    {
        Id = id;
        Email = email;
        PhoneNumber = phoneNumber;
        Username = username;
    }

    public void UpdateProfile(string? email, string? phoneNumber, string? username)
    {
        Email = email;
        PhoneNumber = phoneNumber;
        Username = username;
    }
}
