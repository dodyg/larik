-- Larik project database, version 1. Published with the format so that others can read projects.
CREATE TABLE IF NOT EXISTS operations (
    sequence INTEGER PRIMARY KEY,
    operation_id TEXT NOT NULL UNIQUE,
    project_id TEXT NOT NULL,
    payload BLOB NOT NULL
) STRICT;
CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL) STRICT;
CREATE TABLE nodes (
    node_id TEXT PRIMARY KEY, parent_id TEXT NOT NULL, position INTEGER NOT NULL,
    kind TEXT NOT NULL, title TEXT NOT NULL, markdown TEXT) STRICT;
CREATE TABLE assets (digest TEXT PRIMARY KEY, extension TEXT NOT NULL) STRICT;
CREATE TABLE removals (digest TEXT PRIMARY KEY, extension TEXT NOT NULL) STRICT;
CREATE TABLE receipts (intent_id TEXT PRIMARY KEY, type TEXT NOT NULL, digest TEXT NOT NULL) STRICT;
CREATE TABLE search_pending (node_id TEXT PRIMARY KEY, generation INTEGER NOT NULL) STRICT;
-- The stable view for independent recovery. Folders have a null body. A system root has the zero parent.
CREATE VIEW LarikSourceV1 AS SELECT node_id, parent_id, position, title, markdown FROM nodes;
PRAGMA user_version = 1;
