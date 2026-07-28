using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VideoMaker.Infrastructure.DB.Migrations
{
    /// <inheritdoc />
    public partial class EnableProjectChangeNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE OR REPLACE FUNCTION public.notify_video_project_row_change()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $function$
                DECLARE
                    project_id uuid;
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        project_id := OLD."Id";
                    ELSE
                        project_id := NEW."Id";
                    END IF;

                    PERFORM pg_notify(
                        'videomaker_project_changed',
                        project_id::text);

                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;
                    END IF;

                    RETURN NEW;
                END;
                $function$;

                CREATE OR REPLACE FUNCTION public.notify_video_project_child_change()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $function$
                DECLARE
                    project_id uuid;
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        project_id := OLD."ProjectId";
                    ELSE
                        project_id := NEW."ProjectId";
                    END IF;

                    PERFORM pg_notify(
                        'videomaker_project_changed',
                        project_id::text);

                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;
                    END IF;

                    RETURN NEW;
                END;
                $function$;

                CREATE OR REPLACE FUNCTION public.notify_video_project_asset_change()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $function$
                DECLARE
                    scene_id uuid;
                    project_id uuid;
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        scene_id := OLD."SceneId";
                    ELSE
                        scene_id := NEW."SceneId";
                    END IF;

                    SELECT "ProjectId"
                    INTO project_id
                    FROM "Scenes"
                    WHERE "Id" = scene_id;

                    IF project_id IS NOT NULL THEN
                        PERFORM pg_notify(
                            'videomaker_project_changed',
                            project_id::text);
                    END IF;

                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;
                    END IF;

                    RETURN NEW;
                END;
                $function$;

                CREATE OR REPLACE FUNCTION public.notify_video_project_usage_change()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $function$
                DECLARE
                    project_id uuid;
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        project_id := OLD."VideoId";
                    ELSE
                        project_id := NEW."VideoId";
                    END IF;

                    IF project_id IS NOT NULL THEN
                        PERFORM pg_notify(
                            'videomaker_project_changed',
                            project_id::text);
                    END IF;

                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;
                    END IF;

                    RETURN NEW;
                END;
                $function$;

                CREATE TRIGGER projects_realtime_change
                AFTER INSERT OR UPDATE OR DELETE ON "Projects"
                FOR EACH ROW
                EXECUTE FUNCTION public.notify_video_project_row_change();

                CREATE TRIGGER scripts_realtime_change
                AFTER INSERT OR UPDATE OR DELETE ON "Scripts"
                FOR EACH ROW
                EXECUTE FUNCTION public.notify_video_project_child_change();

                CREATE TRIGGER scenes_realtime_change
                AFTER INSERT OR UPDATE OR DELETE ON "Scenes"
                FOR EACH ROW
                EXECUTE FUNCTION public.notify_video_project_child_change();

                CREATE TRIGGER project_jobs_realtime_change
                AFTER INSERT OR UPDATE OR DELETE ON "ProjectJobs"
                FOR EACH ROW
                EXECUTE FUNCTION public.notify_video_project_child_change();

                CREATE TRIGGER assets_realtime_change
                AFTER INSERT OR UPDATE OR DELETE ON "Assets"
                FOR EACH ROW
                EXECUTE FUNCTION public.notify_video_project_asset_change();

                CREATE TRIGGER video_api_usages_realtime_change
                AFTER INSERT OR UPDATE OR DELETE ON "VideoApiUsages"
                FOR EACH ROW
                EXECUTE FUNCTION public.notify_video_project_usage_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TRIGGER IF EXISTS video_api_usages_realtime_change
                    ON "VideoApiUsages";
                DROP TRIGGER IF EXISTS assets_realtime_change
                    ON "Assets";
                DROP TRIGGER IF EXISTS project_jobs_realtime_change
                    ON "ProjectJobs";
                DROP TRIGGER IF EXISTS scenes_realtime_change
                    ON "Scenes";
                DROP TRIGGER IF EXISTS scripts_realtime_change
                    ON "Scripts";
                DROP TRIGGER IF EXISTS projects_realtime_change
                    ON "Projects";

                DROP FUNCTION IF EXISTS
                    public.notify_video_project_usage_change();
                DROP FUNCTION IF EXISTS
                    public.notify_video_project_asset_change();
                DROP FUNCTION IF EXISTS
                    public.notify_video_project_child_change();
                DROP FUNCTION IF EXISTS
                    public.notify_video_project_row_change();
                """);
        }
    }
}
