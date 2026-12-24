using FluentMigrator;

namespace WB.UI.Designer.Migrations.PlainStore
{
    // Users copied by M201904051250_MigrateUsers got LockoutEnabled = false unless they were locked out.
    // Identity never locks out such accounts, so failed login attempts would stay unlimited for them.
    [Migration(2026_12_24_18_00)]
    public class M202612241800_FixLockoutEnabledForLegacyUsers : ForwardOnlyMigration
    {
        public override void Up()
        {
            this.Execute.Sql(@"UPDATE plainstore.""AspNetUsers""
SET ""LockoutEnabled"" = TRUE
WHERE ""LockoutEnabled"" = FALSE;");
        }
    }
}
