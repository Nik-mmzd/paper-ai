-- Times are stored as Unix milliseconds (UTC).

CREATE TABLE sources (
    id              INTEGER PRIMARY KEY,
    plugin_id       TEXT    NOT NULL,
    name            TEXT    NOT NULL,
    settings_json   TEXT    NOT NULL DEFAULT '{}',
    enabled         INTEGER NOT NULL DEFAULT 1,
    cursor          TEXT,
    created_at      INTEGER NOT NULL,
    last_fetch_at   INTEGER,
    last_status     TEXT,               -- ok | error
    last_error      TEXT,
    last_item_count INTEGER
);

CREATE TABLE items (
    id                   INTEGER PRIMARY KEY,
    source_id            INTEGER NOT NULL REFERENCES sources (id) ON DELETE CASCADE,
    external_id          TEXT    NOT NULL,
    published_at         INTEGER NOT NULL,
    fetched_at           INTEGER NOT NULL,
    url                  TEXT,
    title                TEXT,
    text                 TEXT    NOT NULL,
    links_json           TEXT    NOT NULL DEFAULT '[]',
    reply_to_external_id TEXT,
    context_only         INTEGER NOT NULL DEFAULT 0,
    needs_full_text      INTEGER NOT NULL DEFAULT 0,
    full_text            TEXT,
    full_text_status     TEXT,          -- ok | failed
    rule_verdict         TEXT,          -- pass | ad
    rule_reason          TEXT,
    analysis_hash        TEXT,          -- hash of the prompt and input the analysis was made for
    analysis_verdict     TEXT,          -- keep | ad | skip
    analysis_json        TEXT,
    UNIQUE (source_id, external_id)
);

CREATE INDEX ix_items_published_at ON items (published_at);
CREATE INDEX ix_items_reply_to ON items (source_id, reply_to_external_id);

CREATE TABLE runs (
    id                INTEGER PRIMARY KEY,
    started_at        INTEGER NOT NULL,
    finished_at       INTEGER,
    trigger           TEXT    NOT NULL, -- manual | scheduled | command_line | cli
    mode              TEXT    NOT NULL, -- since_last | period
    period_from       INTEGER,
    period_to         INTEGER,
    status            TEXT    NOT NULL, -- running | succeeded | empty | failed | cancelled
    error             TEXT,
    counters_json     TEXT    NOT NULL DEFAULT '{}',
    prompt_tokens     INTEGER NOT NULL DEFAULT 0,
    completion_tokens INTEGER NOT NULL DEFAULT 0,
    issue_id          INTEGER
);

CREATE INDEX ix_runs_started_at ON runs (started_at);

CREATE TABLE issues (
    id            INTEGER PRIMARY KEY,
    run_id        INTEGER REFERENCES runs (id) ON DELETE SET NULL,
    created_at    INTEGER NOT NULL,
    period_from   INTEGER NOT NULL,
    period_to     INTEGER NOT NULL,
    mode          TEXT    NOT NULL,
    trigger       TEXT    NOT NULL,
    language      TEXT    NOT NULL,
    data_json     TEXT    NOT NULL,
    pdf_path      TEXT,
    markdown_path TEXT
);

CREATE INDEX ix_issues_created_at ON issues (created_at);

-- Every post the issue consumed, with what happened to it. Posts that failed or were cut by
-- limits are not recorded, so the next run picks them up again.
CREATE TABLE issue_items (
    issue_id INTEGER NOT NULL REFERENCES issues (id) ON DELETE CASCADE,
    item_id  INTEGER NOT NULL REFERENCES items (id) ON DELETE CASCADE,
    role     TEXT    NOT NULL,          -- note | duplicate | dropped | ad_rule | ad_model | skip | context
    PRIMARY KEY (issue_id, item_id)
);

CREATE INDEX ix_issue_items_item ON issue_items (item_id);
