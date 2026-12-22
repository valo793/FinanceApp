START TRANSACTION;
-- Removes the Finance Sync history for good: import records (deduplication of every later resend) and the
-- revision counter (the phone refuses anything older than what it has seen). NOT part of a rollback: to roll back,
-- run the previous image and leave these tables in place (LEIA-ME.md). Refuses to run without an explicit opt-in.
DO $FS$
BEGIN
    IF coalesce(current_setting('financesync.purge', true), '') <> 'yes' THEN
        RAISE EXCEPTION 'purge.sql removes the Finance Sync history for good: run SET financesync.purge = ''yes''; first (see LEIA-ME.md)';
    END IF;
END $FS$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    DROP TABLE import_entries;
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    DROP TABLE sync_outbox;
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    DROP TABLE sync_state;
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    DROP TABLE import_batches;
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    DELETE FROM "__EFMigrationsHistory"
    WHERE "MigrationId" = '20261222000701_AddFinanceSync';
    END IF;
END $EF$;
COMMIT;

