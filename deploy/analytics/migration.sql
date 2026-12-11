START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    ALTER TABLE transactions ALTER COLUMN "InvestmentQuantity" TYPE numeric(28,8);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    ALTER TABLE transactions ADD "FeesAmount" numeric(19,4);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    ALTER TABLE transactions ADD "TaxesAmount" numeric(19,4);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    ALTER TABLE investments ALTER COLUMN "Quantity" TYPE numeric(28,8);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    CREATE TABLE index_rates (
        "IndexCode" character varying(20) NOT NULL,
        "RefDate" date NOT NULL,
        "Rate" numeric(18,10) NOT NULL,
        CONSTRAINT "PK_index_rates" PRIMARY KEY ("IndexCode", "RefDate")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    CREATE TABLE investment_events (
        "Id" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "InvestmentId" uuid NOT NULL,
        "EventType" character varying(20) NOT NULL,
        "EventDate" date NOT NULL,
        "QuantityDelta" numeric(28,8) NOT NULL,
        "CostDelta" numeric(28,8) NOT NULL,
        "SplitFactor" numeric(18,8),
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        "LockVersion" bigint NOT NULL,
        CONSTRAINT "PK_investment_events" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_investment_events_investments_InvestmentId" FOREIGN KEY ("InvestmentId") REFERENCES investments ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    CREATE TABLE investment_price_marks (
        "InvestmentId" uuid NOT NULL,
        "MarkDate" date NOT NULL,
        "UserId" uuid NOT NULL,
        "UnitPrice" numeric(19,4) NOT NULL,
        CONSTRAINT "PK_investment_price_marks" PRIMARY KEY ("InvestmentId", "MarkDate"),
        CONSTRAINT "FK_investment_price_marks_investments_InvestmentId" FOREIGN KEY ("InvestmentId") REFERENCES investments ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    CREATE TABLE market_prices (
        "Symbol" character varying(40) NOT NULL,
        "PriceDate" date NOT NULL,
        "Open" numeric(24,10) NOT NULL,
        "High" numeric(24,10) NOT NULL,
        "Low" numeric(24,10) NOT NULL,
        "Close" numeric(24,10) NOT NULL,
        "Volume" bigint NOT NULL,
        "CurrencyCode" character(3) NOT NULL,
        CONSTRAINT "PK_market_prices" PRIMARY KEY ("Symbol", "PriceDate")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    CREATE TABLE market_sync_states (
        "SeriesKey" character varying(60) NOT NULL,
        "LastAttemptAt" timestamp with time zone,
        "LastSuccessAt" timestamp with time zone,
        "LastError" character varying(500),
        "CoveredFrom" date,
        CONSTRAINT "PK_market_sync_states" PRIMARY KEY ("SeriesKey")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    CREATE TABLE projection_settings (
        "UserId" uuid NOT NULL,
        "TargetAmount" numeric(19,4),
        "TargetDate" date,
        "MonthlyContribution" numeric(19,4),
        "DesiredMonthlyIncome" numeric(19,4),
        "PersonalReturnTarget" numeric(9,6),
        "WithdrawalRate" numeric(9,6) NOT NULL,
        "InflationRate" numeric(9,6) NOT NULL,
        "PessimisticRealReturn" numeric(9,6) NOT NULL,
        "BaseRealReturn" numeric(9,6) NOT NULL,
        "OptimisticRealReturn" numeric(9,6) NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_projection_settings" PRIMARY KEY ("UserId")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    CREATE INDEX "IX_investment_events_InvestmentId" ON investment_events ("InvestmentId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    CREATE INDEX "IX_investment_events_UserId_InvestmentId_EventDate" ON investment_events ("UserId", "InvestmentId", "EventDate");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    CREATE INDEX "IX_investment_price_marks_UserId" ON investment_price_marks ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261211223516_AddAnalyticsFoundation') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261211223516_AddAnalyticsFoundation', '10.0.15');
    END IF;
END $EF$;
COMMIT;

