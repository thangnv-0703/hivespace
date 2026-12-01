-- FEAT-013 (FR-INV-010, FR-INV-011, design §4.2): retiring removed variants, stock movements, and the idempotency
-- record of ApplyStockChanges.
ALTER TABLE stock ADD COLUMN retired_at timestamptz NULL;

CREATE TABLE stock_movements (
    id             uuid         PRIMARY KEY DEFAULT gen_random_uuid(),
    variant_id     uuid         NOT NULL REFERENCES stock (variant_id),
    change         integer      NOT NULL CHECK (change <> 0),
    reason         varchar(16)  NOT NULL CHECK (reason IN ('adjust', 'reserve', 'release', 'consume')),
    reference      varchar(100) NOT NULL,
    on_hand_after  integer      NOT NULL,
    reserved_after integer      NOT NULL,
    created_at     timestamptz  NOT NULL
);

CREATE INDEX ix_stock_movements_variant ON stock_movements (variant_id, created_at);

CREATE TABLE stock_changes (
    change_id  uuid        PRIMARY KEY,
    applied_at timestamptz NOT NULL
);
