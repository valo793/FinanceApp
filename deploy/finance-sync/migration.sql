START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    CREATE TABLE import_batches (
        "Id" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "AccountId" uuid NOT NULL,
        "IdempotencyKey" character(64) NOT NULL,
        "FileSha256" character(64) NOT NULL,
        "Adapter" character varying(60) NOT NULL,
        "AdapterVersion" character varying(20) NOT NULL,
        "BindingId" character varying(60) NOT NULL,
        "PeriodStart" date NOT NULL,
        "PeriodEnd" date NOT NULL,
        "PeriodSource" character varying(30) NOT NULL,
        "ReconciliationStatus" character varying(20) NOT NULL,
        "Status" character varying(20) NOT NULL,
        "Inserted" integer NOT NULL,
        "Skipped" integer NOT NULL,
        "Linked" integer NOT NULL,
        "Reasons" text NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_import_batches" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_import_batches_accounts_AccountId" FOREIGN KEY ("AccountId") REFERENCES accounts ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    CREATE TABLE sync_outbox (
        "Id" bigint GENERATED ALWAYS AS IDENTITY,
        "UserId" uuid NOT NULL,
        "Revision" bigint NOT NULL,
        "Changes" character varying(300) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "PublishedAt" timestamp with time zone,
        CONSTRAINT "PK_sync_outbox" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    CREATE TABLE sync_state (
        "UserId" uuid NOT NULL,
        "Revision" bigint NOT NULL,
        "PublishedRevision" bigint NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        "PublishedAt" timestamp with time zone,
        CONSTRAINT "PK_sync_state" PRIMARY KEY ("UserId"),
        CONSTRAINT "CK_sync_state_published" CHECK ("PublishedRevision" <= "Revision")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    CREATE TABLE import_entries (
        "Id" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "AccountId" uuid NOT NULL,
        "BatchId" uuid NOT NULL,
        "TransactionId" uuid NOT NULL,
        "DedupeKey" character varying(140) NOT NULL,
        "EntryId" character varying(36) NOT NULL,
        "Kind" character varying(30) NOT NULL,
        "PostedDate" date NOT NULL,
        "AmountMinor" bigint NOT NULL,
        "CounterpartyAccountId" uuid,
        "ReversesEntryId" character varying(36),
        "HasExternalId" boolean NOT NULL,
        "FullDay" boolean NOT NULL,
        "FileSha256" character(64) NOT NULL,
        "Linked" boolean NOT NULL,
        CONSTRAINT "PK_import_entries" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_import_entries_accounts_AccountId" FOREIGN KEY ("AccountId") REFERENCES accounts ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_import_entries_import_batches_BatchId" FOREIGN KEY ("BatchId") REFERENCES import_batches ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_import_entries_transactions_TransactionId" FOREIGN KEY ("TransactionId") REFERENCES transactions ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    CREATE INDEX "IX_import_batches_AccountId" ON import_batches ("AccountId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    CREATE UNIQUE INDEX "IX_import_batches_IdempotencyKey" ON import_batches ("IdempotencyKey");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    CREATE INDEX "IX_import_batches_UserId_AccountId_Status" ON import_batches ("UserId", "AccountId", "Status");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    CREATE UNIQUE INDEX "IX_import_entries_AccountId_DedupeKey" ON import_entries ("AccountId", "DedupeKey");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    CREATE INDEX "IX_import_entries_BatchId" ON import_entries ("BatchId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    CREATE INDEX "IX_import_entries_TransactionId" ON import_entries ("TransactionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    CREATE INDEX "IX_import_entries_UserId" ON import_entries ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    CREATE INDEX "IX_sync_outbox_PublishedAt" ON sync_outbox ("PublishedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    CREATE UNIQUE INDEX "IX_sync_outbox_UserId_Revision" ON sync_outbox ("UserId", "Revision");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222000701_AddFinanceSync') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261222000701_AddFinanceSync', '10.0.15');
    END IF;
END $EF$;
COMMIT;

