using Microsoft.EntityFrameworkCore;
using Nala.Core.Auth;
using Nala.Core.Users;
using Nala.Sql;
using Nala.Sql.Account;
using Nala.Sql.Auth;
using Nala.Tests.Support;

namespace Nala.Tests.Postgres.Sql;

[Category("Postgres")]
public class AuthentikLinkRepositoryTests
{
    private const string Issuer = "https://identity.example/application/o/nala/";
    private readonly DateTimeOffset now = DateTimeOffset.UtcNow;

    [Test]
    public async Task Only_the_originating_session_can_confirm_and_the_proof_is_consumed()
    {
        var open = await TestDatabase.CreateAsync();
        await using var db = open();
        var (user, session) = await SeedAsync(db, "caregiver");
        var (other, otherSession) = await SeedAsync(db, "other");
        var repository = new AuthentikLinkRepository(db);
        var id = await ProveAsync(repository, user, session, "subject");

        Assert.That(await repository.ConfirmAsync(id, other.Id, otherSession.Id, now, default), Is.False);
        Assert.That(await repository.ConfirmAsync(id, user.Id, session.Id, now, default), Is.True);
        Assert.That(await repository.ConfirmAsync(id, user.Id, session.Id, now, default), Is.False);
        Assert.That(await db.Set<AuthentikIdentityLink>().Select(link => link.UserId).SingleAsync(), Is.EqualTo(user.Id));
    }

    [Test]
    public async Task Concurrent_confirmations_cannot_assign_a_subject_to_two_users()
    {
        var open = await TestDatabase.CreateAsync();
        await using var firstDb = open();
        await using var secondDb = open();
        var (first, firstSession) = await SeedAsync(firstDb, "first");
        var (second, secondSession) = await SeedAsync(secondDb, "second");
        var firstRepository = new AuthentikLinkRepository(firstDb);
        var secondRepository = new AuthentikLinkRepository(secondDb);
        var firstProof = await ProveAsync(firstRepository, first, firstSession, "subject");
        var secondProof = await ProveAsync(secondRepository, second, secondSession, "subject");

        var results = await Task.WhenAll(
            firstRepository.ConfirmAsync(firstProof, first.Id, firstSession.Id, now, default),
            secondRepository.ConfirmAsync(secondProof, second.Id, secondSession.Id, now, default));

        Assert.That(results, Is.EquivalentTo(new[] { true, false }));
        Assert.That(await firstDb.Set<AuthentikIdentityLink>().CountAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task A_revoked_session_or_expired_proof_cannot_be_confirmed()
    {
        var open = await TestDatabase.CreateAsync();
        await using var db = open();
        var (user, session) = await SeedAsync(db, "caregiver");
        var repository = new AuthentikLinkRepository(db);
        var id = await ProveAsync(repository, user, session, "subject");

        Assert.That(await repository.ConfirmAsync(id, user.Id, session.Id, now.AddMinutes(5), default), Is.False);
        await db.Set<Session>().Where(s => s.Id == session.Id).ExecuteDeleteAsync();
        Assert.That(await repository.ConfirmAsync(id, user.Id, session.Id, now, default), Is.False);
        Assert.That(await db.Set<AuthentikIdentityLink>().AnyAsync(), Is.False);
    }

    [Test]
    public async Task A_different_subject_cannot_replace_an_active_link_and_the_original_pair_is_idempotent()
    {
        var open = await TestDatabase.CreateAsync();
        await using var db = open();
        var (user, session) = await SeedAsync(db, "caregiver");
        var repository = new AuthentikLinkRepository(db);
        var original = await ProveAsync(repository, user, session, "original");
        var conflict = await ProveAsync(repository, user, session, "replacement");
        var duplicate = await ProveAsync(repository, user, session, "original");

        Assert.That(await repository.ConfirmAsync(original, user.Id, session.Id, now, default), Is.True);
        Assert.That(await repository.ConfirmAsync(conflict, user.Id, session.Id, now, default), Is.False);
        Assert.That(await repository.ConfirmAsync(duplicate, user.Id, session.Id, now, default), Is.True);
        Assert.That((await db.Set<AuthentikIdentityLink>().SingleAsync()).Subject, Is.EqualTo("original"));
    }

    [Test]
    public async Task Concurrent_account_deletion_cannot_leave_an_active_link()
    {
        var open = await TestDatabase.CreateAsync();
        await using var firstDb = open();
        await using var secondDb = open();
        var (user, session) = await SeedAsync(firstDb, "caregiver");
        var repository = new AuthentikLinkRepository(firstDb);
        var id = await ProveAsync(repository, user, session, "subject");

        var deleting = await secondDb.Set<User>().SingleAsync();
        deleting.DeletedAt = now;
        deleting.PasswordHash = null;
        deleting.Email = null;
        await Task.WhenAll(
            repository.ConfirmAsync(id, user.Id, session.Id, now, default),
            new AccountRepository(secondDb).DeleteAsync(deleting, now));

        Assert.That(await firstDb.Set<AuthentikIdentityLink>().AnyAsync(link => link.RetiredAt == null), Is.False);
        Assert.That(await firstDb.Set<AuthentikLinkIntent>().AnyAsync(), Is.False);
    }

    private async Task<Guid> ProveAsync(AuthentikLinkRepository repository, User user, Session session, string subject)
    {
        var id = Guid.NewGuid();
        await repository.BeginAsync(id, user.Id, session.Id, now, now.AddMinutes(5), default);
        Assert.That(await repository.ProveAsync(id, Issuer, subject, "Provider account", now, default), Is.True);
        return id;
    }

    private async Task<(User, Session)> SeedAsync(NalaDbContext db, string name)
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            DisplayName = name,
            PreferredLanguage = "en",
            Email = $"{name}@example.com",
            PasswordHash = "local-password-hash",
            CreatedAt = now,
        };
        var session = new Session { Id = Guid.NewGuid(), UserId = user.Id, CreatedAt = now, LastSeenAt = now };
        db.AddRange(user, session);
        await db.SaveChangesAsync();
        return (user, session);
    }
}
