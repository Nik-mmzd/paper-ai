-- Small values the application keeps between starts, for example how far the scheduler has looked.
CREATE TABLE app_state (
    key   TEXT PRIMARY KEY,
    value TEXT NOT NULL
);
