using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VideoMaker.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchemaWithAiProviders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // This first migration also upgrades databases created by the previous
            // EnsureCreated-based version. CREATE/ALTER IF NOT EXISTS keeps that
            // path data-preserving while still creating a complete fresh schema.
            migrationBuilder.Sql(
                """
                CREATE TABLE IF NOT EXISTS "Projects" (
                    "Id" uuid NOT NULL,
                    "Title" character varying(160) NOT NULL,
                    "OriginalQuestion" character varying(8000) NOT NULL,
                    "Status" character varying(32) NOT NULL,
                    "ProgressPercent" integer NOT NULL,
                    "FinalVideoPath" text NULL,
                    "LastError" text NULL,
                    "CreatedAt" timestamp with time zone NOT NULL,
                    "UpdatedAt" timestamp with time zone NOT NULL,
                    CONSTRAINT "PK_Projects" PRIMARY KEY ("Id")
                );

                CREATE TABLE IF NOT EXISTS "ProjectJobs" (
                    "Id" uuid NOT NULL,
                    "ProjectId" uuid NOT NULL,
                    "SceneId" uuid NULL,
                    "Type" character varying(32) NOT NULL,
                    "Status" character varying(24) NOT NULL,
                    "Attempts" integer NOT NULL,
                    "Error" character varying(4000) NULL,
                    "CreatedAt" timestamp with time zone NOT NULL,
                    "AvailableAt" timestamp with time zone NULL,
                    "StartedAt" timestamp with time zone NULL,
                    "CompletedAt" timestamp with time zone NULL,
                    CONSTRAINT "PK_ProjectJobs" PRIMARY KEY ("Id"),
                    CONSTRAINT "FK_ProjectJobs_Projects_ProjectId"
                        FOREIGN KEY ("ProjectId") REFERENCES "Projects" ("Id") ON DELETE CASCADE
                );

                CREATE TABLE IF NOT EXISTS "Scenes" (
                    "Id" uuid NOT NULL,
                    "ProjectId" uuid NOT NULL,
                    "Order" integer NOT NULL,
                    "Narration" character varying(4000) NOT NULL,
                    "DurationSeconds" double precision NOT NULL,
                    "VisualType" character varying(32) NOT NULL,
                    "Prompt" character varying(4000) NOT NULL,
                    "Caption" character varying(500) NOT NULL,
                    "Status" character varying(32) NOT NULL,
                    "AudioDurationSeconds" double precision NULL,
                    "VideoDurationSeconds" double precision NULL,
                    "AlignmentFilePath" character varying(500) NULL,
                    "ExternalJobId" character varying(1000) NULL,
                    "ErrorMessage" character varying(1000) NULL,
                    "AttemptCount" integer NOT NULL,
                    "StartedAt" timestamp with time zone NULL,
                    "CompletedAt" timestamp with time zone NULL,
                    CONSTRAINT "PK_Scenes" PRIMARY KEY ("Id"),
                    CONSTRAINT "FK_Scenes_Projects_ProjectId"
                        FOREIGN KEY ("ProjectId") REFERENCES "Projects" ("Id") ON DELETE CASCADE
                );

                CREATE TABLE IF NOT EXISTS "Scripts" (
                    "Id" uuid NOT NULL,
                    "ProjectId" uuid NOT NULL,
                    "Title" character varying(200) NOT NULL,
                    "Hook" character varying(2000) NOT NULL,
                    "FullText" text NOT NULL,
                    "Conclusion" character varying(2000) NOT NULL,
                    "Provider" character varying(80) NOT NULL,
                    "Model" character varying(120) NOT NULL,
                    CONSTRAINT "PK_Scripts" PRIMARY KEY ("Id"),
                    CONSTRAINT "FK_Scripts_Projects_ProjectId"
                        FOREIGN KEY ("ProjectId") REFERENCES "Projects" ("Id") ON DELETE CASCADE
                );

                CREATE TABLE IF NOT EXISTS "Assets" (
                    "Id" uuid NOT NULL,
                    "SceneId" uuid NOT NULL,
                    "Type" character varying(24) NOT NULL,
                    "FilePath" character varying(500) NOT NULL,
                    "Provider" character varying(80) NOT NULL,
                    "Model" character varying(120) NOT NULL,
                    "ExternalJobId" character varying(1000) NULL,
                    "DurationSeconds" double precision NULL,
                    "CreatedAt" timestamp with time zone NOT NULL,
                    CONSTRAINT "PK_Assets" PRIMARY KEY ("Id"),
                    CONSTRAINT "FK_Assets_Scenes_SceneId"
                        FOREIGN KEY ("SceneId") REFERENCES "Scenes" ("Id") ON DELETE CASCADE
                );

                ALTER TABLE "ProjectJobs"
                    ADD COLUMN IF NOT EXISTS "AvailableAt" timestamp with time zone NULL;

                ALTER TABLE "Scripts"
                    ADD COLUMN IF NOT EXISTS "Title" character varying(200) NOT NULL DEFAULT '',
                    ADD COLUMN IF NOT EXISTS "Hook" character varying(2000) NOT NULL DEFAULT '',
                    ADD COLUMN IF NOT EXISTS "Conclusion" character varying(2000) NOT NULL DEFAULT '',
                    ADD COLUMN IF NOT EXISTS "Provider" character varying(80) NOT NULL DEFAULT '',
                    ADD COLUMN IF NOT EXISTS "Model" character varying(120) NOT NULL DEFAULT '';

                ALTER TABLE "Scripts"
                    ALTER COLUMN "Title" DROP DEFAULT,
                    ALTER COLUMN "Hook" DROP DEFAULT,
                    ALTER COLUMN "Conclusion" DROP DEFAULT,
                    ALTER COLUMN "Provider" DROP DEFAULT,
                    ALTER COLUMN "Model" DROP DEFAULT;

                ALTER TABLE "Scenes"
                    ADD COLUMN IF NOT EXISTS "Caption" character varying(500) NOT NULL DEFAULT '',
                    ADD COLUMN IF NOT EXISTS "AudioDurationSeconds" double precision NULL,
                    ADD COLUMN IF NOT EXISTS "VideoDurationSeconds" double precision NULL,
                    ADD COLUMN IF NOT EXISTS "AlignmentFilePath" character varying(500) NULL,
                    ADD COLUMN IF NOT EXISTS "ExternalJobId" character varying(1000) NULL,
                    ADD COLUMN IF NOT EXISTS "ErrorMessage" character varying(1000) NULL,
                    ADD COLUMN IF NOT EXISTS "AttemptCount" integer NOT NULL DEFAULT 0,
                    ADD COLUMN IF NOT EXISTS "StartedAt" timestamp with time zone NULL,
                    ADD COLUMN IF NOT EXISTS "CompletedAt" timestamp with time zone NULL;

                ALTER TABLE "Scenes"
                    ALTER COLUMN "Caption" DROP DEFAULT,
                    ALTER COLUMN "AttemptCount" DROP DEFAULT;

                ALTER TABLE "Assets"
                    ADD COLUMN IF NOT EXISTS "Model" character varying(120) NOT NULL DEFAULT '',
                    ADD COLUMN IF NOT EXISTS "ExternalJobId" character varying(1000) NULL,
                    ADD COLUMN IF NOT EXISTS "DurationSeconds" double precision NULL;

                ALTER TABLE "Assets"
                    ALTER COLUMN "Model" DROP DEFAULT;

                CREATE INDEX IF NOT EXISTS "IX_Assets_SceneId"
                    ON "Assets" ("SceneId");
                CREATE INDEX IF NOT EXISTS "IX_ProjectJobs_ProjectId"
                    ON "ProjectJobs" ("ProjectId");
                CREATE INDEX IF NOT EXISTS "IX_ProjectJobs_Status_AvailableAt_CreatedAt"
                    ON "ProjectJobs" ("Status", "AvailableAt", "CreatedAt");
                CREATE INDEX IF NOT EXISTS "IX_Projects_CreatedAt"
                    ON "Projects" ("CreatedAt");
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Scenes_ProjectId_Order"
                    ON "Scenes" ("ProjectId", "Order");
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Scripts_ProjectId"
                    ON "Scripts" ("ProjectId");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Assets");

            migrationBuilder.DropTable(
                name: "ProjectJobs");

            migrationBuilder.DropTable(
                name: "Scripts");

            migrationBuilder.DropTable(
                name: "Scenes");

            migrationBuilder.DropTable(
                name: "Projects");
        }
    }
}
