IF OBJECT_ID(N'dbo.Positions', N'U') IS NULL
CREATE TABLE dbo.Positions (
    PositionId nvarchar(80) NOT NULL CONSTRAINT PK_Positions PRIMARY KEY,
    Symbol nvarchar(40) NOT NULL,
    Side varchar(10) NOT NULL,
    OpenedAt datetimeoffset(3) NOT NULL,
    ClosedAt datetimeoffset(3) NOT NULL,
    AverageOpenPrice decimal(28,12) NULL,
    AverageClosePrice decimal(28,12) NULL,
    OpenQuantity decimal(28,12) NULL,
    CloseQuantity decimal(28,12) NULL,
    Leverage decimal(12,4) NULL,
    MarginMode varchar(20) NULL,
    GrossPnl decimal(28,12) NULL,
    TradingFee decimal(28,12) NULL,
    FundingCashFlow decimal(28,12) NULL,
    InitialMargin decimal(28,12) NULL,
    RawJson nvarchar(max) NOT NULL,
    ImportedAt datetimeoffset(3) NOT NULL CONSTRAINT DF_Positions_ImportedAt DEFAULT SYSUTCDATETIME()
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Positions_ClosedAt' AND object_id = OBJECT_ID(N'dbo.Positions'))
    CREATE INDEX IX_Positions_ClosedAt ON dbo.Positions(ClosedAt DESC) INCLUDE(Symbol, Side, GrossPnl, TradingFee, FundingCashFlow);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Positions_Symbol_ClosedAt' AND object_id = OBJECT_ID(N'dbo.Positions'))
    CREATE INDEX IX_Positions_Symbol_ClosedAt ON dbo.Positions(Symbol, ClosedAt DESC);

IF OBJECT_ID(N'dbo.TradeFills', N'U') IS NULL
CREATE TABLE dbo.TradeFills (
    FillId nvarchar(100) NOT NULL CONSTRAINT PK_TradeFills PRIMARY KEY,
    OrderId nvarchar(100) NULL,
    Symbol nvarchar(40) NOT NULL,
    Price decimal(28,12) NOT NULL,
    Quantity decimal(28,12) NOT NULL,
    Side varchar(10) NOT NULL,
    TradeSide varchar(30) NULL,
    Fee decimal(28,12) NULL,
    FeeCoin nvarchar(20) NULL,
    ExecutedAt datetimeoffset(3) NOT NULL,
    RawJson nvarchar(max) NOT NULL
);
IF COL_LENGTH(N'dbo.TradeFills', N'FeeCoin') IS NULL
    ALTER TABLE dbo.TradeFills ADD FeeCoin nvarchar(20) NULL;
IF COL_LENGTH(N'dbo.TradeFills', N'Fee') IS NOT NULL
    ALTER TABLE dbo.TradeFills ALTER COLUMN Fee decimal(28,12) NULL;
IF COL_LENGTH(N'dbo.TradeFills', N'TradeSide') IS NOT NULL
    ALTER TABLE dbo.TradeFills ALTER COLUMN TradeSide varchar(30) NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_TradeFills_Symbol_ExecutedAt' AND object_id = OBJECT_ID(N'dbo.TradeFills'))
    CREATE INDEX IX_TradeFills_Symbol_ExecutedAt ON dbo.TradeFills(Symbol, ExecutedAt DESC);

IF OBJECT_ID(N'dbo.FundingRates', N'U') IS NULL
CREATE TABLE dbo.FundingRates (
    Symbol nvarchar(40) NOT NULL,
    SettledAt datetimeoffset(3) NOT NULL,
    Rate decimal(20,12) NOT NULL,
    RawJson nvarchar(max) NOT NULL,
    CONSTRAINT PK_FundingRates PRIMARY KEY(Symbol, SettledAt)
);

IF OBJECT_ID(N'dbo.PositionFunding', N'U') IS NULL
CREATE TABLE dbo.PositionFunding (
    RecordId nvarchar(100) NOT NULL CONSTRAINT PK_PositionFunding PRIMARY KEY,
    PositionId nvarchar(80) NULL,
    Symbol nvarchar(40) NOT NULL,
    SettledAt datetimeoffset(3) NOT NULL,
    Amount decimal(28,12) NOT NULL,
    RawJson nvarchar(max) NOT NULL,
    CONSTRAINT FK_PositionFunding_Positions FOREIGN KEY(PositionId) REFERENCES dbo.Positions(PositionId)
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PositionFunding_Symbol_SettledAt' AND object_id = OBJECT_ID(N'dbo.PositionFunding'))
    CREATE INDEX IX_PositionFunding_Symbol_SettledAt ON dbo.PositionFunding(Symbol, SettledAt DESC);

IF OBJECT_ID(N'dbo.PositionSnapshots', N'U') IS NULL
CREATE TABLE dbo.PositionSnapshots (
    SnapshotId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PositionSnapshots PRIMARY KEY,
    PositionId nvarchar(80) NULL,
    Symbol nvarchar(40) NOT NULL,
    CapturedAt datetimeoffset(3) NOT NULL,
    Leverage decimal(12,4) NULL,
    PositionValue decimal(28,12) NULL,
    Margin decimal(28,12) NULL,
    UnrealizedPnl decimal(28,12) NULL,
    RawJson nvarchar(max) NOT NULL,
    CONSTRAINT FK_PositionSnapshots_Positions FOREIGN KEY(PositionId) REFERENCES dbo.Positions(PositionId)
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PositionSnapshots_Symbol_CapturedAt' AND object_id = OBJECT_ID(N'dbo.PositionSnapshots'))
    CREATE INDEX IX_PositionSnapshots_Symbol_CapturedAt ON dbo.PositionSnapshots(Symbol, CapturedAt DESC);
