namespace Ticketing.Ticketing.Domain;

/// <summary>
/// Vòng đời vé. CHỈ có <see cref="Issued"/> vì phạm vi đã triển khai là phát hành
/// (TICKETING-001). <c>Revoked</c>/<c>CheckedIn</c> thuộc TICKETING-003 (refund/revoke)
/// và check-in của Admission — chưa có ở đây, và enum sẽ mở rộng bằng migration additively
/// khi các feature đó được triển khai.
/// </summary>
public enum TicketStatus
{
    Issued = 0
}
