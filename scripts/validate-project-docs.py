#!/usr/bin/env python3
"""
Lightweight project documentation & governance validator for NOVA.
Uses Python 3 standard library only (zero external dependencies).
Never modifies repository files.
"""

from __future__ import annotations

import argparse
import os
import re
import subprocess
import sys
from pathlib import Path

VALID_STATUSES = {
    "NOT_STARTED",
    "PLANNED",
    "IN_PROGRESS",
    "IMPLEMENTED",
    "TESTED",
    "VERIFIED",
    "BLOCKED",
    "REGRESSION",
}

REQUIRED_FILES = [
    "README.md",
    "CHANGELOG.md",
    "PROJECT_STATUS.md",
    "FEATURE_MATRIX.md",
    "ROADMAP.md",
    "ARCHITECTURE.md",
    "SECURITY_MODEL.md",
    "TEST_REPORT.md",
    "DECISIONS.md",
    "CONTRIBUTING.md",
    "AGENTS.md",
    "docs/development/PHASE_TRACKER.md",
    "docs/development/CHANGE_IMPACT_LOG.md",
    "docs/development/RELEASE_CHECKLIST.md",
]

REQUIRED_HEADINGS: dict[str, list[str]] = {
    "README.md": ["Product Vision", "Supported Features", "Technology Stack", "Installation", "Platform"],
    "CHANGELOG.md": ["Unreleased", "5.0.0"],
    "PROJECT_STATUS.md": ["Current Phase", "Overall Project Health", "Last Known Verification"],
    "FEATURE_MATRIX.md": ["Feature Inventory"],
    "ROADMAP.md": ["Priority Overview", "Phase 0", "Phase 2"],
    "ARCHITECTURE.md": ["Core Modules", "Dependency Graph", "Data Flows", "Provider Integrations"],
    "SECURITY_MODEL.md": ["Core Security Principles", "NovaToolActionGate", "Secret Protection"],
    "TEST_REPORT.md": ["Exact Commands", "NOT Executed"],
    "DECISIONS.md": ["ADR-001", "ADR-006"],
    "CONTRIBUTING.md": ["Branch & Commit Practices", "Testing Requirements", "Strict Status Taxonomy"],
    "AGENTS.md": ["Required Pre-Change Reading", "Non-Negotiable Engineering Rules", "Required Documentation Updates"],
    "docs/development/PHASE_TRACKER.md": ["PHASE_TRACKER"],
    "docs/development/CHANGE_IMPACT_LOG.md": ["Entries"],
    "docs/development/RELEASE_CHECKLIST.md": ["Automated Builds & Tests", "Security Verification", "Packaging & Asset Verification"],
}

CODE_CHANGE_PREFIXES = (
    "Nova.Core/",
    "WindowsNotchPro/",
    "WindowsNotch/",
    "NovaUpdater/",
    "src/",
    "server.ts",
    "installer/",
)


def strip_fenced_code(text: str) -> str:
    return re.sub(r"```[\s\S]*?```", "", text)


def check_required_files_and_headings(root: Path, errors: list[str]) -> None:
    for rel in REQUIRED_FILES:
        p = root / rel
        if not p.is_file():
            errors.append(f"Missing required documentation file: {rel}")
            continue
        content = p.read_text(encoding="utf-8", errors="ignore")
        if len(content.strip()) < 50:
            errors.append(f"Documentation file appears empty or stubbed: {rel}")
            continue
        for expected in REQUIRED_HEADINGS.get(rel, []):
            if expected.lower() not in content.lower():
                errors.append(f"{rel}: missing expected heading/section marker '{expected}'")


def check_internal_markdown_links(root: Path, errors: list[str]) -> int:
    checked = 0
    link_re = re.compile(r"\[[^\]]*\]\(([^)]+)\)")
    for rel in REQUIRED_FILES:
        p = root / rel
        if not p.is_file():
            continue
        cleaned = strip_fenced_code(p.read_text(encoding="utf-8", errors="ignore"))
        for match in link_re.finditer(cleaned):
            raw_target = match.group(1).strip()
            if (
                not raw_target
                or raw_target.startswith(("http://", "https://", "mailto:", "#"))
                or "<" in raw_target
                or ">" in raw_target
            ):
                continue
            target_path = raw_target.split("#", 1)[0].strip()
            if not target_path:
                continue
            checked += 1
            resolved = (p.parent / target_path).resolve()
            try:
                resolved.relative_to(root.resolve())
            except ValueError:
                errors.append(f"{rel}: link escapes repository root -> '{raw_target}'")
                continue
            if not resolved.exists():
                errors.append(f"{rel}: broken internal Markdown link -> '{raw_target}'")
    return checked


def extract_status_tokens(cell: str) -> list[str]:
    tokens = re.findall(r"`([A-Z_]+)`", cell)
    return tokens


def check_feature_matrix_statuses(root: Path, errors: list[str]) -> int:
    p = root / "FEATURE_MATRIX.md"
    if not p.is_file():
        return 0
    lines = p.read_text(encoding="utf-8", errors="ignore").splitlines()
    checked = 0
    in_inventory = False
    for idx, line in enumerate(lines, 1):
        if line.strip().startswith("## 1. Feature Inventory"):
            in_inventory = True
            continue
        if in_inventory and line.strip().startswith("## "):
            break
        if not in_inventory or not line.strip().startswith("|"):
            continue
        parts = [c.strip() for c in line.strip().strip("|").split("|")]
        if len(parts) < 5 or parts[0].startswith("Feature") or set(parts[0]) <= {"-"}:
            continue
        for col_name, col_idx in (
            ("Implementation Status", 2),
            ("Test Status", 3),
            ("Runtime Verification Status", 4),
        ):
            tokens = extract_status_tokens(parts[col_idx])
            if not tokens:
                errors.append(f"FEATURE_MATRIX.md:{idx}: missing backticked status enum in {col_name}: '{parts[col_idx]}'")
                continue
            for tok in tokens:
                checked += 1
                if tok not in VALID_STATUSES:
                    errors.append(
                        f"FEATURE_MATRIX.md:{idx}: invalid status '{tok}' in {col_name} (allowed: {sorted(VALID_STATUSES)})"
                    )
    return checked


def check_phase_tracker_statuses(root: Path, errors: list[str]) -> int:
    p = root / "docs/development/PHASE_TRACKER.md"
    if not p.is_file():
        return 0
    lines = p.read_text(encoding="utf-8", errors="ignore").splitlines()
    checked = 0
    for idx, line in enumerate(lines, 1):
        if not line.strip().startswith("|"):
            continue
        parts = [c.strip() for c in line.strip().strip("|").split("|")]
        if len(parts) < 4 or parts[0].startswith("Phase ID") or set(parts[0]) <= {"-"}:
            continue
        tokens = extract_status_tokens(parts[2])
        if not tokens:
            errors.append(f"docs/development/PHASE_TRACKER.md:{idx}: missing backticked status enum: '{parts[2]}'")
            continue
        for tok in tokens:
            checked += 1
            if tok not in VALID_STATUSES:
                errors.append(
                    f"docs/development/PHASE_TRACKER.md:{idx}: invalid status '{tok}' (allowed: {sorted(VALID_STATUSES)})"
                )
    return checked


def check_changelog_for_code_changes(root: Path, base_ref: str, head_ref: str, warnings: list[str], errors: list[str]) -> None:
    if not (root / ".git").exists():
        warnings.append("Diff check skipped: no .git directory present in current workspace.")
        return
    try:
        proc = subprocess.run(
            ["git", "diff", "--name-only", base_ref, head_ref],
            cwd=str(root),
            capture_output=True,
            text=True,
            check=False,
        )
    except OSError as exc:
        warnings.append(f"Diff check skipped: git unavailable ({exc}).")
        return

    if proc.returncode != 0:
        warnings.append(f"Diff check skipped: git diff returned {proc.returncode}.")
        return

    changed = [line.strip().replace("\\", "/") for line in proc.stdout.splitlines() if line.strip()]
    code_changed = [f for f in changed if any(f.startswith(pref) for pref in CODE_CHANGE_PREFIXES)]
    if not code_changed:
        return

    touched_changelog = "CHANGELOG.md" in changed
    touched_impact = "docs/development/CHANGE_IMPACT_LOG.md" in changed
    if not touched_changelog and not touched_impact:
        errors.append(
            f"Code changes detected ({len(code_changed)} files, e.g. {code_changed[0]}) without updating "
            "CHANGELOG.md or docs/development/CHANGE_IMPACT_LOG.md."
        )


def main() -> int:
    parser = argparse.ArgumentParser(description="Validate NOVA project documentation & tracking conventions.")
    parser.add_argument("--root", default=".", help="Repository root directory")
    parser.add_argument("--check-diff", action="store_true", help="Verify code diffs update CHANGELOG.md or CHANGE_IMPACT_LOG.md")
    parser.add_argument("--base-ref", default=os.environ.get("BASE_REF", "HEAD~1"), help="Git base ref for --check-diff")
    parser.add_argument("--head-ref", default=os.environ.get("HEAD_REF", "HEAD"), help="Git head ref for --check-diff")
    args = parser.parse_args()

    root = Path(args.root).resolve()
    errors: list[str] = []
    warnings: list[str] = []

    check_required_files_and_headings(root, errors)
    links_checked = check_internal_markdown_links(root, errors)
    fm_statuses = check_feature_matrix_statuses(root, errors)
    pt_statuses = check_phase_tracker_statuses(root, errors)

    if args.check_diff:
        check_changelog_for_code_changes(root, args.base_ref, args.head_ref, warnings, errors)

    print(
        f"NOVA Docs Validator: files={len(REQUIRED_FILES)} links={links_checked} "
        f"feature_statuses={fm_statuses} phase_statuses={pt_statuses}"
    )
    for w in warnings:
        print(f"WARN: {w}")
    if errors:
        print("VALIDATION FAILED:")
        for e in errors:
            print(f" - {e}")
        return 1

    print("ALL DOCUMENTATION GOVERNANCE CHECKS PASSED")
    return 0


if __name__ == "__main__":
    sys.exit(main())
