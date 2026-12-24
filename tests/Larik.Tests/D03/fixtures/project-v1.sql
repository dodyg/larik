-- A version 1 project as first published. Never regenerate it: it stands for files already on disk.
PRAGMA journal_mode = WAL;
BEGIN;
CREATE TABLE operations (sequence INTEGER PRIMARY KEY, operation_id TEXT NOT NULL UNIQUE, project_id TEXT NOT NULL, replica_id TEXT NOT NULL, replica_sequence INTEGER, payload BLOB NOT NULL, UNIQUE (project_id, replica_id, replica_sequence)) STRICT;
CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL) STRICT;
CREATE TABLE nodes (node_id TEXT PRIMARY KEY, parent_id TEXT NOT NULL, position INTEGER NOT NULL, kind TEXT NOT NULL, title TEXT NOT NULL, markdown TEXT, generation INTEGER NOT NULL DEFAULT 0) STRICT;
CREATE TABLE revisions (revision_id TEXT PRIMARY KEY, node_id TEXT NOT NULL, base_revision_id TEXT NOT NULL, sequence INTEGER NOT NULL) STRICT;
CREATE TABLE assets (digest TEXT PRIMARY KEY, extension TEXT NOT NULL) STRICT;
CREATE TABLE removals (digest TEXT PRIMARY KEY, extension TEXT NOT NULL) STRICT;
CREATE TABLE receipts (intent_id TEXT PRIMARY KEY, type TEXT NOT NULL, digest TEXT NOT NULL) STRICT;
CREATE TABLE search_pending (node_id TEXT PRIMARY KEY, generation INTEGER NOT NULL) STRICT;
CREATE TABLE checkpoints (sequence INTEGER PRIMARY KEY, sha256 TEXT NOT NULL, state BLOB NOT NULL) STRICT;
CREATE TABLE bodies (sha256 TEXT PRIMARY KEY, body BLOB NOT NULL) STRICT;
CREATE TABLE history_refs (digest TEXT PRIMARY KEY) STRICT;
CREATE VIEW LarikSourceV1 AS SELECT node_id, parent_id, position, title, markdown FROM nodes;
INSERT INTO meta VALUES ('project_id', 'd0300000-0000-4000-8000-0000000000a1'), ('root_id', 'd0300000-0000-4000-8000-0000000000a2'),
    ('format_version', '1'), ('markdown_version', '1'), ('content_generation', '2');
INSERT INTO operations VALUES (1, 'd0300000-0000-4000-8000-0000000000b1', 'd0300000-0000-4000-8000-0000000000a1', 'd0300000-0000-4000-8000-0000000000c2', NULL, CAST(
    '{"schemaVersion":1,"operationId":"d0300000-0000-4000-8000-0000000000b1","projectId":"d0300000-0000-4000-8000-0000000000a1","actorId":"d0300000-0000-4000-8000-0000000000c1","replicaId":"d0300000-0000-4000-8000-0000000000c2","timestamp":"2026-12-24T00:00:00+00:00","baseVersion":0,"sequence":1,"events":[{"kind":"nodeCreated","nodeId":"d0300000-0000-4000-8000-0000000000a3","parentId":"d0300000-0000-4000-8000-0000000000a2","position":0,"nodeKind":"document","title":"Scene"}]}' AS BLOB));
INSERT INTO operations VALUES (2, 'd0300000-0000-4000-8000-0000000000b2', 'd0300000-0000-4000-8000-0000000000a1', 'd0300000-0000-4000-8000-0000000000c2', NULL, CAST(
    '{"schemaVersion":1,"operationId":"d0300000-0000-4000-8000-0000000000b2","projectId":"d0300000-0000-4000-8000-0000000000a1","actorId":"d0300000-0000-4000-8000-0000000000c1","replicaId":"d0300000-0000-4000-8000-0000000000c2","timestamp":"2026-12-24T00:00:01+00:00","baseVersion":1,"sequence":2,"events":[{"kind":"bodyReplaced","nodeId":"d0300000-0000-4000-8000-0000000000a3","source":"# مرحبا  \r\n**open"}]}' AS BLOB));
INSERT INTO nodes VALUES ('d0300000-0000-4000-8000-0000000000a3', 'd0300000-0000-4000-8000-0000000000a2', 0, 'document', 'Scene', '# مرحبا  ' || char(13, 10) || '**open', 2);
PRAGMA user_version = 1;
COMMIT;
