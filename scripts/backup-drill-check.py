"""Checks a database restored from the backup.

Prints the integrity check, each table's row count and when the
newest change was made. Prints no row content: the output lands in
a public CI log. Exits non-zero if the file is damaged or empty.
"""

import sqlite3
import sys
from datetime import datetime, timezone


def main(path: str) -> int:
    db = sqlite3.connect(f"file:{path}?mode=ro", uri=True)
    integrity = db.execute("PRAGMA integrity_check").fetchone()[0]
    print(f"integrity_check: {integrity}")
    tables = [
        row[0]
        for row in db.execute(
            "SELECT name FROM sqlite_master WHERE type = 'table'"
            " AND name NOT LIKE 'sqlite_%' ORDER BY name"
        )
    ]
    for table in tables:
        count = db.execute(f'SELECT COUNT(*) FROM "{table}"').fetchone()[0]
        print(f"{table}: {count} rows")

    newest = db.execute(
        'SELECT MAX("Id"), MAX("At") FROM "Changes"'
    ).fetchone()
    print(f"newest change: number {newest[0]}, made {newest[1]}")
    print(f"checked at: {datetime.now(timezone.utc).isoformat()}")
    items = db.execute('SELECT COUNT(*) FROM "Items"').fetchone()[0]
    return 0 if integrity == "ok" and items > 0 else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1]))
