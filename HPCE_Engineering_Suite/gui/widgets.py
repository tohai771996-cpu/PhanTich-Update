# -*- coding: utf-8 -*-
"""
widgets.py - Các thành phần giao diện chuẩn Windows 11 Fluent Design / WinUI 3
(SettingCard, InfoBar Toast, StatusBadge, FolderPicker, ConsoleLog).
"""
import time
from tkinter import filedialog
import customtkinter as ctk
from .theme import Theme

class CardFrame(ctk.CTkFrame):
    """Khung Card WinUI 3 bo góc với viền mờ 1px và đổ bóng nhẹ"""
    def __init__(self, parent, title="", subtitle="", **kwargs):
        defaults = {
            "corner_radius": Theme.RADIUS_CARD,
            "fg_color": Theme.BG_CARD,
            "border_color": Theme.BORDER,
            "border_width": 1
        }
        defaults.update(kwargs)
        super().__init__(parent, **defaults)

        if title or subtitle:
            self.header_frame = ctk.CTkFrame(self, fg_color="transparent")
            self.header_frame.pack(fill="x", padx=16, pady=(14, 8))

            if title:
                self.lbl_title = ctk.CTkLabel(
                    self.header_frame, 
                    text=title, 
                    font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=13, weight="bold"),
                    text_color=Theme.TEXT_MAIN
                )
                self.lbl_title.pack(anchor="w")

            if subtitle:
                self.lbl_sub = ctk.CTkLabel(
                    self.header_frame, 
                    text=subtitle, 
                    font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11),
                    text_color=Theme.TEXT_MUTED
                )
                self.lbl_sub.pack(anchor="w", pady=(1, 0))


class SettingCard(ctk.CTkFrame):
    """
    WinUI 3 SettingCard (chuẩn PyQt-Fluent-Widgets):
    Bên trái: Icon + Tiêu đề + Mô tả chi tiết
    Bên phải: Widget tương tác (Switch, ComboBox, Nút bấm)
    """
    def __init__(self, parent, title, desc="", icon="", right_widget_cls=None, right_widget_kwargs=None, **kwargs):
        defaults = {
            "corner_radius": 8,
            "fg_color": Theme.BG_CARD_INNER,
            "border_color": Theme.BORDER,
            "border_width": 1
        }
        defaults.update(kwargs)
        super().__init__(parent, **defaults)

        # Cột trái: Icon & Text
        left_box = ctk.CTkFrame(self, fg_color="transparent")
        left_box.pack(side="left", fill="both", expand=True, padx=12, pady=10)

        title_row = ctk.CTkFrame(left_box, fg_color="transparent")
        title_row.pack(anchor="w", fill="x")

        if icon:
            lbl_ico = ctk.CTkLabel(title_row, text=icon, font=ctk.CTkFont(size=14))
            lbl_ico.pack(side="left", padx=(0, 8))

        lbl_t = ctk.CTkLabel(
            title_row, 
            text=title, 
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12, weight="bold"),
            text_color=Theme.TEXT_MAIN
        )
        lbl_t.pack(side="left")

        if desc:
            lbl_d = ctk.CTkLabel(
                left_box, 
                text=desc, 
                font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11),
                text_color=Theme.TEXT_MUTED
            )
            lbl_d.pack(anchor="w", pady=(2, 0))

        # Cột phải: Control widget
        self.right_widget = None
        if right_widget_cls:
            r_kwargs = right_widget_kwargs or {}
            self.right_widget = right_widget_cls(self, **r_kwargs)
            self.right_widget.pack(side="right", padx=12, pady=10)


class InfoBar(ctk.CTkFrame):
    """
    WinUI 3 InfoBar Toast (Thông báo nổi trượt êm ái, tự động ẩn sau vài giây).
    Thay thế triệt để các hộp thoại messagebox pop-up gây gián đoạn công việc.
    """
    def __init__(self, parent, **kwargs):
        super().__init__(parent, corner_radius=8, border_width=1, **kwargs)
        self.pack_forget()

        self.inner_frame = ctk.CTkFrame(self, fg_color="transparent")
        self.inner_frame.pack(fill="x", padx=12, pady=8)

        self.lbl_icon = ctk.CTkLabel(self.inner_frame, text="ℹ️", font=ctk.CTkFont(size=14))
        self.lbl_icon.pack(side="left", padx=(0, 8))

        text_box = ctk.CTkFrame(self.inner_frame, fg_color="transparent")
        text_box.pack(side="left", fill="x", expand=True)

        self.lbl_title = ctk.CTkLabel(
            text_box, 
            text="Thông báo", 
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12, weight="bold"),
            text_color=Theme.TEXT_MAIN
        )
        self.lbl_title.pack(anchor="w")

        self.lbl_msg = ctk.CTkLabel(
            text_box, 
            text="", 
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11),
            text_color=Theme.TEXT_MUTED
        )
        self.lbl_msg.pack(anchor="w")

        btn_close = ctk.CTkButton(
            self.inner_frame, 
            text="✕", 
            width=24, 
            height=24, 
            corner_radius=4,
            fg_color="transparent", 
            hover_color=Theme.BG_SIDEBAR_HOVER,
            text_color=Theme.TEXT_MUTED,
            font=ctk.CTkFont(size=11, weight="bold"),
            command=self.hide
        )
        btn_close.pack(side="right", padx=(8, 0))

        self._hide_timer = None

    def show(self, title, message="", bar_type="info", duration_ms=4000):
        configs = {
            "success": ("✓", Theme.SUCCESS_SUBTLE, Theme.SUCCESS[1], ("#047857", "#10B981")),
            "warning": ("⚠", Theme.WARNING_SUBTLE, Theme.WARNING[1], ("#B45309", "#F59E0B")),
            "error":   ("✕", Theme.DANGER_SUBTLE, Theme.DANGER[1], ("#B91C1C", "#EF4444")),
            "info":    ("ℹ", Theme.PRIMARY_SUBTLE, Theme.PRIMARY[1], ("#1D4ED8", "#3B82F6")),
        }
        icon_char, bg_col, border_col, title_col = configs.get(bar_type, configs["info"])

        self.configure(fg_color=bg_col, border_color=border_col)
        self.lbl_icon.configure(text=icon_char, text_color=title_col[1])
        self.lbl_title.configure(text=title, text_color=title_col[0])
        self.lbl_msg.configure(text=message)

        # Hiển thị trượt
        self.grid()

        if self._hide_timer:
            self.after_cancel(self._hide_timer)
        if duration_ms > 0:
            self._hide_timer = self.after(duration_ms, self.hide)

    def hide(self):
        self.grid_remove()


class FolderPicker(ctk.CTkFrame):
    """Thành phần chọn thư mục với Entry bo góc và nút Duyệt đồng bộ"""
    def __init__(self, parent, label_text="Thư Mục:", placeholder="Chọn đường dẫn...", on_change=None, **kwargs):
        super().__init__(parent, fg_color="transparent", **kwargs)
        self.on_change = on_change

        self.lbl = ctk.CTkLabel(
            self, 
            text=label_text, 
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11, weight="bold"),
            text_color=Theme.TEXT_MAIN
        )
        self.lbl.pack(anchor="w", pady=(2, 2))

        entry_row = ctk.CTkFrame(self, fg_color="transparent")
        entry_row.pack(fill="x")

        self.entry = ctk.CTkEntry(
            entry_row, 
            placeholder_text=placeholder, 
            height=32,
            corner_radius=Theme.RADIUS_INPUT,
            border_color=Theme.BORDER,
            border_width=1,
            fg_color=Theme.BG_CARD_INNER,
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11)
        )
        self.entry.pack(side="left", fill="x", expand=True, padx=(0, 6))

        self.btn = ctk.CTkButton(
            entry_row, 
            text="📁 Duyệt...", 
            width=85, 
            height=32,
            corner_radius=Theme.RADIUS_INPUT,
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11, weight="bold"),
            fg_color=Theme.BG_SIDEBAR,
            hover_color=Theme.BG_SIDEBAR_HOVER,
            text_color=Theme.TEXT_MAIN,
            border_color=Theme.BORDER,
            border_width=1,
            command=self._browse
        )
        self.btn.pack(side="right")

    def _browse(self):
        folder = filedialog.askdirectory(title=self.lbl.cget("text"))
        if folder:
            self.set_path(folder)
            if self.on_change:
                self.on_change(folder)

    def get_path(self):
        return self.entry.get().strip()

    def set_path(self, path):
        self.entry.delete(0, "end")
        self.entry.insert(0, path)


class ConsoleLog(ctk.CTkFrame):
    """Hộp hiển thị log phong cách Modern Terminal (macOS/VS Code Dark & Clean)"""
    def __init__(self, parent, title="TERMINAL OUTPUT", height=160, **kwargs):
        defaults = {
            "corner_radius": Theme.RADIUS_CARD,
            "fg_color": Theme.CONSOLE_BG,
            "border_color": Theme.CONSOLE_BORDER,
            "border_width": 1
        }
        defaults.update(kwargs)
        super().__init__(parent, **defaults)

        header = ctk.CTkFrame(self, height=26, fg_color="transparent")
        header.pack(fill="x", padx=10, pady=(6, 4))

        # Mac / Terminal indicator dots
        dots_frame = ctk.CTkFrame(header, fg_color="transparent")
        dots_frame.pack(side="left")
        ctk.CTkLabel(dots_frame, text="●", text_color="#EF4444", font=ctk.CTkFont(size=11)).pack(side="left", padx=1)
        ctk.CTkLabel(dots_frame, text="●", text_color="#F59E0B", font=ctk.CTkFont(size=11)).pack(side="left", padx=1)
        ctk.CTkLabel(dots_frame, text="●", text_color="#10B981", font=ctk.CTkFont(size=11)).pack(side="left", padx=1)

        lbl = ctk.CTkLabel(
            header, 
            text=f"  {title}", 
            font=ctk.CTkFont(family=Theme.FONT_MONO, size=10, weight="bold"),
            text_color="#94A3B8"
        )
        lbl.pack(side="left")

        btn_clear = ctk.CTkButton(
            header, 
            text="Xóa", 
            width=50, 
            height=20, 
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=10),
            fg_color="#1E293B", 
            hover_color="#334155",
            text_color="#94A3B8",
            corner_radius=4,
            command=self.clear
        )
        btn_clear.pack(side="right")

        self.txt = ctk.CTkTextbox(
            self, 
            font=ctk.CTkFont(family=Theme.FONT_MONO, size=11), 
            wrap="word", 
            height=height,
            fg_color="transparent",
            text_color="#38BDF8"
        )
        self.txt.pack(fill="both", expand=True, padx=8, pady=(0, 6))

    def log(self, message):
        timestamp = time.strftime("[%H:%M:%S] ")
        self.txt.insert("end", timestamp + message + "\n")
        self.txt.see("end")

    def clear(self):
        self.txt.delete("1.0", "end")


class StatusBadge(ctk.CTkFrame):
    """Pill badge nhỏ gọn hiển thị trạng thái hoặc định dạng file (Fluent Chips)"""
    def __init__(self, parent, text="", badge_type="default", **kwargs):
        colors = {
            "default": (Theme.BG_CARD_INNER, Theme.TEXT_MUTED),
            "primary": (Theme.PRIMARY_SUBTLE, Theme.PRIMARY),
            "success": (Theme.SUCCESS_SUBTLE, Theme.SUCCESS),
            "warning": (Theme.WARNING_SUBTLE, Theme.WARNING),
            "danger":  (Theme.DANGER_SUBTLE, Theme.DANGER),
        }
        bg_col, txt_col = colors.get(badge_type, colors["default"])
        super().__init__(parent, corner_radius=Theme.RADIUS_PILL, fg_color=bg_col, **kwargs)
        self.lbl = ctk.CTkLabel(
            self, text=text, 
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=10, weight="bold"),
            text_color=txt_col[0] if isinstance(txt_col, tuple) else txt_col
        )
        self.lbl.pack(padx=8, pady=2)
