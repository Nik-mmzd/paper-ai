-- Editions. The settings of earlier versions become the edition "main"; everything stored until now belongs to it.

-- Which sources an edition reads. A source is fetched once and its posts are shared; each edition analyses them with
-- its own prompt.
CREATE TABLE edition_sources (
    edition_id TEXT    NOT NULL,
    source_id  INTEGER NOT NULL REFERENCES sources (id) ON DELETE CASCADE,
    PRIMARY KEY (edition_id, source_id)
);

INSERT INTO edition_sources (edition_id, source_id) SELECT 'main', id FROM sources;

-- Issues and runs belong to an edition; issue numbers count within the edition. Earlier issues keep the numbers
-- they were shown with (their ids).
ALTER TABLE issues ADD COLUMN edition_id TEXT NOT NULL DEFAULT 'main';
ALTER TABLE issues ADD COLUMN number INTEGER NOT NULL DEFAULT 0;
UPDATE issues SET number = id;
CREATE INDEX ix_issues_edition ON issues (edition_id, created_at);

ALTER TABLE runs ADD COLUMN edition_id TEXT NOT NULL DEFAULT 'main';
CREATE INDEX ix_runs_edition ON runs (edition_id, started_at);

-- Model analyses of posts, one per edition. An answer is reused by any edition whose prompt and model give the same
-- hash, so a copy of an edition does not pay for the same posts again.
CREATE TABLE item_analyses (
    item_id    INTEGER NOT NULL REFERENCES items (id) ON DELETE CASCADE,
    edition_id TEXT    NOT NULL,
    hash       TEXT    NOT NULL,          -- hash of the model, the prompt and the input
    verdict    TEXT    NOT NULL,          -- keep | ad | skip
    json       TEXT    NOT NULL,
    PRIMARY KEY (item_id, edition_id)
);

CREATE INDEX ix_item_analyses_hash ON item_analyses (item_id, hash);

INSERT INTO item_analyses (item_id, edition_id, hash, verdict, json)
SELECT id, 'main', analysis_hash, analysis_verdict, analysis_json
FROM items
WHERE analysis_hash IS NOT NULL AND analysis_verdict IS NOT NULL AND analysis_json IS NOT NULL;

ALTER TABLE items DROP COLUMN analysis_hash;
ALTER TABLE items DROP COLUMN analysis_verdict;
ALTER TABLE items DROP COLUMN analysis_json;

-- The schedule is looked through per edition.
UPDATE app_state SET key = 'schedule.checked_until.main' WHERE key = 'schedule.checked_until';
