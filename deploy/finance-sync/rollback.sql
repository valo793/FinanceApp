START TRANSACTION;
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

