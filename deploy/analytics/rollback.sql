START TRANSACTION;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    DROP TABLE index_rates;
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    DROP TABLE investment_events;
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    DROP TABLE investment_price_marks;
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    DROP TABLE market_prices;
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    DROP TABLE market_sync_states;
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    DROP TABLE projection_settings;
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    ALTER TABLE transactions DROP COLUMN "FeesAmount";
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    ALTER TABLE transactions DROP COLUMN "TaxesAmount";
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    ALTER TABLE transactions ALTER COLUMN "InvestmentQuantity" TYPE numeric(19,4);
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    ALTER TABLE investments ALTER COLUMN "Quantity" TYPE numeric(19,4);
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    DELETE FROM "__EFMigrationsHistory"
    WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation';
    END IF;
END $EF$;
COMMIT;

