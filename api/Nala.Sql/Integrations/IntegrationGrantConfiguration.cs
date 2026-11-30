using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nala.Core.Families;
using Nala.Core.Integrations;

namespace Nala.Sql.Integrations;

public sealed class IntegrationGrantConfiguration : IEntityTypeConfiguration<IntegrationGrant>
{
    public void Configure(EntityTypeBuilder<IntegrationGrant> grant)
    {
        grant.ToTable("integration_grants");
        grant.HasKey(row => row.Id);
        grant.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        grant.Property(row => row.FamilyId).HasColumnName("family_id");
        grant.Property(row => row.UserId).HasColumnName("user_id");
        grant.Property(row => row.ClientId).HasColumnName("client_id").HasMaxLength(256);
        grant.Property(row => row.AuthorizationId).HasColumnName("authorization_id").HasMaxLength(100);
        grant.HasIndex(row => row.AuthorizationId).IsUnique();
        grant.HasIndex(row => new { row.UserId, row.ClientId, row.FamilyId }).IsUnique();
        grant.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.FamilyId, row.UserId })
            .OnDelete(DeleteBehavior.Cascade);
    }
}
