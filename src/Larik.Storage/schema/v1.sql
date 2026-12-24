-- Larik project database, version 1. Published with the format so that others can read projects.
CREATE TABLE IF NOT EXISTS operations (
    sequence INTEGER PRIMARY KEY,
    operation_id TEXT NOT NULL UNIQUE,
    project_id TEXT NOT NULL,
    -- Version 1 batches have no replica sequence.
    replica_id TEXT NOT NULL,
    replica_sequence INTEGER,
    payload BLOB NOT NULL,
    UNIQUE (project_id, replica_id, replica_sequence)
) STRICT;
CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL) STRICT;
CREATE TABLE nodes (
    node_id TEXT PRIMARY KEY, parent_id TEXT NOT NULL, position INTEGER NOT NULL,
    kind TEXT NOT NULL, title TEXT NOT NULL, markdown TEXT,
    -- The sequence of the last commit that changed this node.
    generation INTEGER NOT NULL DEFAULT 0) STRICT;
CREATE TABLE revisions (
    revision_id TEXT PRIMARY KEY, node_id TEXT NOT NULL, base_revision_id TEXT NOT NULL, sequence INTEGER NOT NULL) STRICT;
CREATE TABLE assets (digest TEXT PRIMARY KEY, extension TEXT NOT NULL) STRICT;
CREATE TABLE removals (digest TEXT PRIMARY KEY, extension TEXT NOT NULL) STRICT;
CREATE TABLE receipts (intent_id TEXT PRIMARY KEY, type TEXT NOT NULL, digest TEXT NOT NULL) STRICT;
CREATE TABLE search_pending (node_id TEXT PRIMARY KEY, generation INTEGER NOT NULL) STRICT;
CREATE TABLE checkpoints (sequence INTEGER PRIMARY KEY, sha256 TEXT NOT NULL, state BLOB NOT NULL) STRICT;
-- Document bodies of the checkpoints, stored once however many checkpoints hold them.
CREATE TABLE bodies (sha256 TEXT PRIMARY KEY, body BLOB NOT NULL) STRICT;
-- Digests that any committed revision named, so that originals are not reclaimed from under history.
CREATE TABLE history_refs (digest TEXT PRIMARY KEY) STRICT;
-- The stable view for independent recovery. Folders have a null body. A system root has the zero parent.
CREATE VIEW LarikSourceV1 AS SELECT node_id, parent_id, position, title, markdown FROM nodes;
PRAGMA user_version = 1;
