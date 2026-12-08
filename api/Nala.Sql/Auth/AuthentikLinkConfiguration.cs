using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nala.Core.Auth;
using Nala.Core.Users;

namespace Nala.Sql.Auth;

public sealed class AuthentikLinkConfiguration : IEntityTypeConfiguration<AuthentikIdentityLink>
{
    public void Configure(EntityTypeBuilder<AuthentikIdentityLink> link)
    {
        link.ToTable("authentik_identity_links");
        link.HasKey(x => new { x.Issuer, x.Subject });
        link.Property(x => x.Issuer).HasColumnName("issuer").HasMaxLength(1024).UseCollation("C");
        link.Property(x => x.Subject).HasColumnName("subject").HasMaxLength(255).UseCollation("C");
        link.Property(x => x.UserId).HasColumnName("user_id");
        link.Property(x => x.CreatedAt).HasColumnName("created_at");
        link.Property(x => x.RetiredAt).HasColumnName("retired_at");
        link.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        link.HasIndex(x => x.UserId).IsUnique().HasFilter("retired_at IS NULL").HasDatabaseName("ux_authentik_active_user");
    }
}

public sealed class AuthentikLinkIntentConfiguration : IEntityTypeConfiguration<AuthentikLinkIntent>
{
    public void Configure(EntityTypeBuilder<AuthentikLinkIntent> intent)
    {
        intent.ToTable("authentik_link_intents");
        intent.HasKey(x => x.Id);
        intent.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        intent.Property(x => x.UserId).HasColumnName("user_id");
        intent.Property(x => x.SessionId).HasColumnName("session_id");
        intent.Property(x => x.CreatedAt).HasColumnName("created_at");
        intent.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        intent.Property(x => x.Issuer).HasColumnName("issuer").HasMaxLength(1024);
        intent.Property(x => x.Subject).HasColumnName("subject").HasMaxLength(255);
        intent.Property(x => x.Label).HasColumnName("label").HasMaxLength(254);
        intent.HasOne<Session>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
        intent.HasIndex(x => x.ExpiresAt).HasDatabaseName("ix_authentik_intents_expiry");
    }
}

public sealed class AuthentikRecoveryConfiguration : IEntityTypeConfiguration<AuthentikRecovery>
{
    public void Configure(EntityTypeBuilder<AuthentikRecovery> recovery)
    {
        recovery.ToTable("authentik_recoveries");
        recovery.HasKey(x => x.UserId);
        recovery.Property(x => x.UserId).HasColumnName("user_id").ValueGeneratedNever();
        recovery.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        recovery.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
