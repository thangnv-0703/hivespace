-- FEAT-012 (FR-INV-001): one stock row per variant, created from Catalog's VariantCreated (design §4.3, D-9).
-- Available = on_hand - reserved is computed by the domain, never stored; the check keeps it at 0 or more (FR-INV-004).
CREATE TABLE stock (
    variant_id  uuid        PRIMARY KEY,
    on_hand     integer     NOT NULL CHECK (on_hand >= 0),
    reserved    integer     NOT NULL DEFAULT 0 CHECK (reserved >= 0 AND reserved <= on_hand),
    created_at  timestamptz NOT NULL,
    updated_at  timestamptz NOT NULL
);
