-- Money spent on the model per run, US dollars. cost_complete = 0 when some request had no known price,
-- so cost_usd is a lower bound.
ALTER TABLE runs ADD COLUMN cost_usd REAL NOT NULL DEFAULT 0;
ALTER TABLE runs ADD COLUMN cost_complete INTEGER NOT NULL DEFAULT 1;
