using ContractDemo.Domain;

namespace ContractDemo.Application;

/// <summary>Creates in-app notifications in the same unit of work as the change that caused them.</summary>
public sealed class NotificationWriter(INotificationRepository notifications, IUserDirectory users, IClock clock)
{
    public void NotifyUser(string userId, Contract contract, string type, string message) =>
        notifications.Add(new Notification
        {
            UserId = userId,
            ContractId = contract.Id,
            Type = type,
            Message = message,
            CreatedAt = clock.UtcNow,
        });

    public async Task NotifyRoleAsync(Contract contract, string role, string type, string message, IEnumerable<string?> exclude, CancellationToken ct)
    {
        var excluded = exclude.Where(e => e is not null).ToHashSet(StringComparer.Ordinal);
        var recipients = (await users.ActiveUserIdsInRoleAsync(contract.OrganizationId, role, ct))
            .Where(userId => !excluded.Contains(userId));
        foreach (var userId in recipients)
        {
            NotifyUser(userId, contract, type, message);
        }
    }
}

/// <summary>The current user's notifications.</summary>
public sealed class NotificationService(INotificationRepository notifications, IUnitOfWork unitOfWork, IClock clock)
{
    public Task<IReadOnlyList<Notification>> ListAsync(Actor actor, bool unreadOnly, CancellationToken ct) =>
        notifications.ForUserAsync(actor.RequireUserId(), unreadOnly, ct);

    public Task<int> UnreadCountAsync(Actor actor, CancellationToken ct) =>
        notifications.UnreadCountAsync(actor.RequireUserId(), ct);

    public async Task MarkReadAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var notification = await notifications.GetAsync(id, ct);
        if (notification is null || !string.Equals(notification.UserId, actor.UserId, StringComparison.Ordinal))
        {
            throw new NotFoundException();
        }

        notification.MarkRead(clock.UtcNow);
        await unitOfWork.SaveChangesAsync(ct);
    }
}
