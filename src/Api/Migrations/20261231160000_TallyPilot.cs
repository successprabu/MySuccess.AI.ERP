using Microsoft.EntityFrameworkCore.Migrations;

namespace Api.Migrations;

public partial class TallyPilot : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
CREATE TABLE [TallyEntries] (
    [Id] int NOT NULL IDENTITY PRIMARY KEY,
    [CompanyId] uniqueidentifier NOT NULL,
    [Kind] nvarchar(16) NOT NULL,
    [SourceKey] nvarchar(100) NOT NULL,
    [Payload] nvarchar(max) NOT NULL,
    [Stamp] datetime2 NOT NULL,
    [TargetId] int NULL,
    [Accepted] nvarchar(max) NULL
);
CREATE UNIQUE INDEX [IX_TallyEntries_CompanyId_Kind_SourceKey] ON [TallyEntries] ([CompanyId], [Kind], [SourceKey]);
CREATE UNIQUE INDEX [IX_TallyEntries_CompanyId_Kind_TargetId] ON [TallyEntries] ([CompanyId], [Kind], [TargetId]) WHERE [TargetId] IS NOT NULL;
""");
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("TallyEntries");
}
