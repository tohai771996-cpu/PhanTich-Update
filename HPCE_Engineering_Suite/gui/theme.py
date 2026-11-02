# -*- coding: utf-8 -*-
"""
theme.py - Hệ thống Design Tokens chuẩn Windows 11 Fluent / WinUI 3 & Modern SaaS.
Học hỏi từ các dự án GitHub hàng đầu (PyQt-Fluent-Widgets, Sun-Valley, Shadcn).
"""

class Theme:
    # 1. BẢNG MÀU MICA & DARK SLATE (LIGHT, DARK)
    # Nền canvas tổng thể
    BG_CANVAS = ("#F8FAFC", "#0B0F19")
    
    # Nền Sidebar (Mica/Acrylic feel)
    BG_SIDEBAR = ("#FFFFFF", "#0F172A")
    BG_SIDEBAR_HOVER = ("#F1F5F9", "#1E293B")
    BG_SIDEBAR_ACTIVE = ("#EFF6FF", "#1E2D4A")
    
    # Nền Card / Khung nội dung (WinUI 3 Surface)
    BG_CARD = ("#FFFFFF", "#1E293B")
    BG_CARD_HOVER = ("#F8FAFC", "#243247")
    BG_CARD_INNER = ("#F8FAFC", "#131C2E")
    
    # Đường viền phân cách 1px tinh tế
    BORDER = ("#E2E8F0", "#334155")
    BORDER_SUBTLE = ("#F1F5F9", "#1E293B")
    
    # Màu Điểm nhấn Windows 11 Accent (Electric Blue / Tech Indigo)
    PRIMARY = ("#2563EB", "#3B82F6")
    PRIMARY_HOVER = ("#1D4ED8", "#2563EB")
    PRIMARY_SUBTLE = ("#EFF6FF", "#172554")
    
    # Trạng thái Thành công / Xác nhận (Emerald Green)
    SUCCESS = ("#059669", "#10B981")
    SUCCESS_HOVER = ("#047857", "#059669")
    SUCCESS_SUBTLE = ("#ECFDF5", "#064E3B")
    
    # Cảnh báo (Amber Gold)
    WARNING = ("#D97706", "#F59E0B")
    WARNING_HOVER = ("#B45309", "#D97706")
    WARNING_SUBTLE = ("#FFFBEB", "#451A03")
    
    # Báo lỗi / Hủy bỏ (Coral Red)
    DANGER = ("#DC2626", "#EF4444")
    DANGER_HOVER = ("#B91C1C", "#DC2626")
    DANGER_SUBTLE = ("#FEF2F2", "#450A0A")
    
    # Màu Chữ Typography (Phân cấp rõ ràng)
    TEXT_MAIN = ("#0F172A", "#F8FAFC")
    TEXT_MUTED = ("#64748B", "#94A3B8")
    TEXT_SUBTLE = ("#94A3B8", "#64748B")
    TEXT_ON_ACCENT = "#FFFFFF"
    
    # Console Terminal (Modern VS Code / macOS)
    CONSOLE_BG = ("#0F172A", "#06090E")
    CONSOLE_FG = ("#38BDF8", "#38BDF8")
    CONSOLE_BORDER = ("#1E293B", "#1E293B")

    # 2. RADIUS & SHAPE TOKENS (WinUI 3 Rounded Geometry)
    RADIUS_CARD = 10
    RADIUS_BTN = 8
    RADIUS_INPUT = 6
    RADIUS_PILL = 14
    RADIUS_BADGE = 5

    # 3. TYPOGRAPHY (Segoe UI Variable / Segoe UI chuẩn Windows 11)
    FONT_FAMILY = "Segoe UI"
    FONT_MONO = "Consolas"
