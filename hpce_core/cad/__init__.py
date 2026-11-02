# -*- coding: utf-8 -*-
"""CAD engine: batch plot qua accoreconsole, quản lý CTB/PC3, gộp PDF kèm bookmark."""

from .cad_com_engine import (
    AutoCADBatchPlotter,
    find_accoreconsole_exe,
    get_autocad_plot_styles_dir,
    get_autocad_plotters_dir,
    list_available_ctb_files,
    list_available_pc3_files,
    list_paper_size_modes,
    ensure_custom_ctb_installed,
    should_skip_layout,
)
from .pdf_merger import merge_pdfs_with_bookmarks

__all__ = [
    "AutoCADBatchPlotter",
    "find_accoreconsole_exe",
    "get_autocad_plot_styles_dir",
    "get_autocad_plotters_dir",
    "list_available_ctb_files",
    "list_available_pc3_files",
    "list_paper_size_modes",
    "ensure_custom_ctb_installed",
    "should_skip_layout",
    "merge_pdfs_with_bookmarks",
]
