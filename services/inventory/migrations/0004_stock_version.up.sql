-- FEAT-018 (design §4.2): the version StockChanged carries, so consumers drop stale deliveries.
ALTER TABLE stock ADD COLUMN version bigint NOT NULL DEFAULT 1;
