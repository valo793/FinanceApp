START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261216184525_HardenAuthentication') THEN
    ALTER TABLE users ADD "MfaChallengeFailures" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261216184525_HardenAuthentication') THEN
    ALTER TABLE users ADD "MfaChallengeId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261216184525_HardenAuthentication') THEN
    ALTER TABLE users ADD "MfaPendingSecret" character varying(100);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261216184525_HardenAuthentication') THEN
    UPDATE users SET "PasswordHashVersion" = 'pbkdf2-v3' WHERE "PasswordHashVersion" = 'argon2id' AND "PasswordHash" LIKE 'AQAAAA%';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261216184525_HardenAuthentication') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261216184525_HardenAuthentication', '10.0.15');
    END IF;
END $EF$;
COMMIT;

