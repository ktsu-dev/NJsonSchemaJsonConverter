## v1.0.61 (patch)

Changes since v1.0.60:

- Write a schema without changing its SchemaVersion, so threads can share it [patch] (Claude)
- Assert the deserialized container before its schema in the #132 tests (Claude)
- Load a $ref-bearing inline schema read with comments or trailing commas [patch] (Claude)

