"""Check a local task record without running any of its commands."""

import argparse
import json
from pathlib import Path


def require_text(record, fields, location):
    if not isinstance(record, dict):
        raise ValueError(f"{location} must be an object")
    for field in fields:
        value = record.get(field)
        if not isinstance(value, str) or not value.strip():
            raise ValueError(f"{location}.{field} needs non-empty text")


def check_task(task, plan):
    require_text(task, ("goal", "inputs", "output", "constraints"), "task")
    criteria = task.get("done_when")
    if not isinstance(criteria, list) or not criteria:
        raise ValueError("done_when needs at least one criterion")

    for index, criterion in enumerate(criteria):
        location = f"done_when[{index}]"
        require_text(criterion, ("check", "expected"), location)
        if not plan:
            require_text(criterion, ("observed",), location)
            if criterion.get("status") != "pass":
                raise ValueError(f"{location}.status must be pass")

    if not plan:
        require_text(task, ("risks", "next_step"), "task")
        for field in ("decisions", "dead_ends", "attempts"):
            entries = task.get(field)
            if not isinstance(entries, list) or any(not isinstance(e, str) or not e.strip() for e in entries):
                raise ValueError(f"{field} must be a list of non-empty notes")
        if not task["attempts"]:
            raise ValueError("attempts needs a command or action and its result")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("record", type=Path)
    parser.add_argument("--plan", action="store_true", help="check only the pre-edit contract")
    args = parser.parse_args()
    try:
        check_task(json.loads(args.record.read_text(encoding="utf-8-sig")), args.plan)
    except (OSError, ValueError) as error:
        parser.error(str(error))
    print("Plan complete" if args.plan else "Evidence record complete")


if __name__ == "__main__":
    main()
