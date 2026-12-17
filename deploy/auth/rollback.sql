START TRANSACTION;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261216184525_HardenAuthentication') THEN
    UPDATE users SET "PasswordHashVersion" = 'argon2id' WHERE "PasswordHashVersion" = 'pbkdf2-v3';
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261216184525_HardenAuthentication') THEN
    ALTER TABLE users DROP COLUMN "MfaChallengeFailures";
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261216184525_HardenAuthentication') THEN
    ALTER TABLE users DROP COLUMN "MfaChallengeId";
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261216184525_HardenAuthentication') THEN
    ALTER TABLE users DROP COLUMN "MfaPendingSecret";
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261216184525_HardenAuthentication') THEN
    DELETE FROM "__EFMigrationsHistory"
    WHERE "MigrationId" = '20261216184525_HardenAuthentication';
    END IF;
END $EF$;
COMMIT;

