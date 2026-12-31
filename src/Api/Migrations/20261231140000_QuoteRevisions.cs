using Microsoft.EntityFrameworkCore.Migrations;

namespace Api.Migrations;

public partial class QuoteRevisions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
CREATE TABLE [QuoteRevisions] (
    [Id] int NOT NULL IDENTITY,
    [CompanyId] uniqueidentifier NOT NULL,
    [EnquiryId] int NOT NULL,
    [Revision] int NOT NULL,
    [Snapshot] nvarchar(max) NOT NULL,
    [CreatedBy] uniqueidentifier NOT NULL,
    [CreatedUtc] datetime2 NOT NULL,
    [Approved] bit NULL,
    [ReviewedBy] uniqueidentifier NULL,
    [ReviewedUtc] datetime2 NULL,
    CONSTRAINT [PK_QuoteRevisions] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_QuoteRevisions_Enquiries_EnquiryId] FOREIGN KEY ([EnquiryId]) REFERENCES [Enquiries] ([Id]) ON DELETE NO ACTION
);
CREATE UNIQUE INDEX [IX_QuoteRevisions_CompanyId_EnquiryId_Revision] ON [QuoteRevisions] ([CompanyId], [EnquiryId], [Revision]);
CREATE INDEX [IX_QuoteRevisions_EnquiryId] ON [QuoteRevisions] ([EnquiryId]);
""");

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("QuoteRevisions");
}
