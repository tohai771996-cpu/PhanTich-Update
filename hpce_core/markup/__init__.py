# -*- coding: utf-8 -*-
"""Markup engine: trích xuất PDF/Excel/Word/MSG, gom nhóm trùng lặp, xuất Excel checklist."""

from .parsers import scan_review_folder
from .consolidator import consolidate_markups
from .excel_exporter import export_consolidation_to_excel

__all__ = [
    "scan_review_folder",
    "consolidate_markups",
    "export_consolidation_to_excel",
]
