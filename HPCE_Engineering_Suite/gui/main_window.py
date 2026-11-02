# -*- coding: utf-8 -*-
"""
main_window.py - Khung ứng dụng mẹ chuẩn Windows 11 Fluent / WinUI 3
(Active Indicator Bar, InfoBar Toast, Segmented Theme Selector).
"""
import os
import customtkinter as ctk
from .theme import Theme
from .widgets import InfoBar

class MainWindow(ctk.CTk):
    def __init__(self, config_store, module_manager):
        super().__init__()

        self.config = config_store
        self.module_manager = module_manager

        # Cấu hình màu nền ứng dụng
        appearance = self.config.get("appearance_mode", "System")
        color_theme = self.config.get("color_theme", "blue")
        ctk.set_appearance_mode(appearance)
        ctk.set_default_color_theme(color_theme)

        # Cấu hình cửa sổ chính
        self.title("HPCE Engineering Suite • Windows 11 Fluent Toolkit")
        self.geometry("1260, 840")
        self.minsize(1080, 720)
        self.configure(fg_color=Theme.BG_CANVAS)

        # Context truyền cho modules
        self.app_context = AppContext(self, self.config)

        self.active_module_id = None
        self.sidebar_items = {}  # {module_id: {'row': CTkFrame, 'bar': CTkFrame, 'btn': CTkButton}}
        self.module_views = {}

        self._build_ui()
        self._load_modules()

    def _build_ui(self):
        # Grid layout: Sidebar (255px) + Main Workspace (1fr)
        self.grid_columnconfigure(0, weight=0, minsize=255)
        self.grid_columnconfigure(1, weight=1)
        self.grid_rowconfigure(0, weight=1)

        # ----------------------------------------------------
        # 1. SIDEBAR TRÁI (WinUI 3 NavigationInterface)
        # ----------------------------------------------------
        self.sidebar = ctk.CTkFrame(
            self, 
            width=255, 
            corner_radius=0, 
            fg_color=Theme.BG_SIDEBAR,
            border_color=Theme.BORDER,
            border_width=1
        )
        self.sidebar.grid(row=0, column=0, sticky="nsew")
        self.sidebar.grid_rowconfigure(2, weight=1)

        # Logo & App Title Area
        self.brand_frame = ctk.CTkFrame(self.sidebar, fg_color="transparent")
        self.brand_frame.grid(row=0, column=0, padx=18, pady=(20, 14), sticky="ew")

        brand_header_row = ctk.CTkFrame(self.brand_frame, fg_color="transparent")
        brand_header_row.pack(anchor="w", fill="x")

        # Logo badge
        badge_logo = ctk.CTkLabel(
            brand_header_row,
            text=" HPCE ",
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12, weight="bold"),
            fg_color=Theme.PRIMARY,
            text_color="#FFFFFF",
            corner_radius=6
        )
        badge_logo.pack(side="left", padx=(0, 8))

        lbl_suite = ctk.CTkLabel(
            brand_header_row,
            text="ENGINEERING",
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=16, weight="bold"),
            text_color=Theme.TEXT_MAIN
        )
        lbl_suite.pack(side="left")

        lbl_tagline = ctk.CTkLabel(
            self.brand_frame,
            text="Hunter Precast • WinUI 3 Suite",
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11),
            text_color=Theme.TEXT_MUTED
        )
        lbl_tagline.pack(anchor="w", pady=(2, 0))

        # Divider
        sep = ctk.CTkFrame(self.sidebar, height=1, fg_color=Theme.BORDER)
        sep.grid(row=1, column=0, sticky="ew", padx=16, pady=(0, 10))

        # Navigation Menu List
        self.nav_scroll = ctk.CTkScrollableFrame(
            self.sidebar, 
            fg_color="transparent",
            label_text="ĐIỀU HƯỚNG TÍNH NĂNG",
            label_font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=10, weight="bold"),
            label_text_color=Theme.TEXT_MUTED
        )
        self.nav_scroll.grid(row=2, column=0, sticky="nsew", padx=6, pady=0)

        # Sidebar Footer
        self.sidebar_footer = ctk.CTkFrame(self.sidebar, fg_color="transparent")
        self.sidebar_footer.grid(row=3, column=0, sticky="ew", padx=16, pady=(10, 16))

        sep_foot = ctk.CTkFrame(self.sidebar_footer, height=1, fg_color=Theme.BORDER)
        sep_foot.pack(fill="x", pady=(0, 10))

        lbl_theme = ctk.CTkLabel(
            self.sidebar_footer, 
            text="Giao diện (Fluent Theme):", 
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11, weight="bold"),
            text_color=Theme.TEXT_MUTED
        )
        lbl_theme.pack(anchor="w", pady=(0, 4))

        # Segmented switch cho Theme
        self.seg_theme = ctk.CTkSegmentedButton(
            self.sidebar_footer,
            values=["System", "Dark", "Light"],
            command=self._change_theme,
            height=28,
            corner_radius=6,
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11)
        )
        self.seg_theme.set(self.config.get("appearance_mode", "System"))
        self.seg_theme.pack(fill="x", pady=(0, 8))

        lbl_foot_ver = ctk.CTkLabel(
            self.sidebar_footer,
            text="v1.0.0 • WinUI 3 Fluent Architecture",
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=10),
            text_color=Theme.TEXT_SUBTLE
        )
        lbl_foot_ver.pack(anchor="w")

        # ----------------------------------------------------
        # 2. VÙNG NỘI DUNG CHÍNH (WORKSPACE AREA)
        # ----------------------------------------------------
        self.main_container = ctk.CTkFrame(self, corner_radius=0, fg_color="transparent")
        self.main_container.grid(row=0, column=1, sticky="nsew", padx=0, pady=0)
        self.main_container.grid_rowconfigure(2, weight=1)
        self.main_container.grid_columnconfigure(0, weight=1)

        # Workspace Header Bar
        self.top_bar = ctk.CTkFrame(
            self.main_container, 
            height=60, 
            corner_radius=0, 
            fg_color=Theme.BG_CARD,
            border_color=Theme.BORDER,
            border_width=1
        )
        self.top_bar.grid(row=0, column=0, sticky="ew")

        # Left of top bar: Module Title & Description
        title_box = ctk.CTkFrame(self.top_bar, fg_color="transparent")
        title_box.pack(side="left", padx=20, pady=8)

        self.lbl_current_title = ctk.CTkLabel(
            title_box, 
            text="Đang tải...", 
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=16, weight="bold"),
            text_color=Theme.TEXT_MAIN
        )
        self.lbl_current_title.pack(anchor="w")

        self.lbl_current_desc = ctk.CTkLabel(
            title_box, 
            text="", 
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11),
            text_color=Theme.TEXT_MUTED
        )
        self.lbl_current_desc.pack(anchor="w", pady=(1, 0))

        # Right of top bar: Quick shortcut to Suite folder
        btn_suite_folder = ctk.CTkButton(
            self.top_bar,
            text="📁 Thư mục Suite",
            width=110,
            height=30,
            corner_radius=Theme.RADIUS_INPUT,
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11, weight="bold"),
            fg_color=Theme.BG_SIDEBAR,
            hover_color=Theme.BG_SIDEBAR_HOVER,
            text_color=Theme.TEXT_MAIN,
            border_color=Theme.BORDER,
            border_width=1,
            command=self._open_suite_dir
        )
        btn_suite_folder.pack(side="right", padx=20)

        # InfoBar Toast Container (Trượt nổi trên đầu workspace)
        self.infobar = InfoBar(self.main_container)
        self.infobar.grid(row=1, column=0, sticky="ew", padx=16, pady=(6, 0))
        self.infobar.grid_remove()

        # View Container (Dynamic Content Frame)
        self.view_container = ctk.CTkFrame(self.main_container, corner_radius=0, fg_color="transparent")
        self.view_container.grid(row=2, column=0, sticky="nsew", padx=16, pady=10)
        self.view_container.grid_rowconfigure(0, weight=1)
        self.view_container.grid_columnconfigure(0, weight=1)

        # Bottom Status Bar
        self.status_bar = ctk.CTkFrame(
            self.main_container, 
            height=28, 
            corner_radius=0, 
            fg_color=Theme.BG_CARD,
            border_color=Theme.BORDER,
            border_width=1
        )
        self.status_bar.grid(row=3, column=0, sticky="ew")

        # Status Dot Indicator
        status_inner = ctk.CTkFrame(self.status_bar, fg_color="transparent")
        status_inner.pack(side="left", padx=16, pady=3)

        self.status_dot = ctk.CTkLabel(status_inner, text="●", text_color="#10B981", font=ctk.CTkFont(size=12))
        self.status_dot.pack(side="left", padx=(0, 6))

        self.lbl_status = ctk.CTkLabel(
            status_inner, 
            text="Sẵn sàng", 
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11),
            text_color=Theme.TEXT_MUTED
        )
        self.lbl_status.pack(side="left")

    def _load_modules(self):
        if not self.module_manager:
            return
        modules = self.module_manager.discover_and_load()

        if not modules:
            lbl_empty = ctk.CTkLabel(self.nav_scroll, text="Chưa có module nào.", text_color=Theme.TEXT_MUTED)
            lbl_empty.pack(pady=20)
            return

        for mod in modules:
            # Container hàng mục menu
            row_frame = ctk.CTkFrame(self.nav_scroll, fg_color="transparent", corner_radius=6)
            row_frame.pack(fill="x", pady=2)

            # WinUI 3 Navigation Indicator Bar (vạch xanh cạnh trái)
            indicator = ctk.CTkFrame(
                row_frame, 
                width=3, 
                height=18, 
                corner_radius=2, 
                fg_color="transparent"
            )
            indicator.pack(side="left", padx=(3, 3))

            btn = ctk.CTkButton(
                row_frame,
                text=f"  {mod.icon}  {mod.title}",
                anchor="w",
                font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12, weight="bold"),
                height=38,
                corner_radius=6,
                fg_color="transparent",
                text_color=Theme.TEXT_MAIN,
                hover_color=Theme.BG_SIDEBAR_HOVER,
                command=lambda m=mod: self.switch_to_module(m.module_id)
            )
            btn.pack(side="left", fill="x", expand=True)

            self.sidebar_items[mod.module_id] = {
                "row": row_frame,
                "bar": indicator,
                "btn": btn
            }

        # Kích hoạt module gần nhất hoặc đầu tiên
        last_mod = self.config.get("last_active_module")
        if last_mod and self.module_manager.get_module(last_mod):
            self.switch_to_module(last_mod)
        else:
            self.switch_to_module(modules[0].module_id)

    def switch_to_module(self, module_id):
        mod = self.module_manager.get_module(module_id)
        if not mod:
            return

        if self.active_module_id and self.active_module_id in self.module_views:
            old_mod = self.module_manager.get_module(self.active_module_id)
            if old_mod:
                old_mod.on_deactivate()
            self.module_views[self.active_module_id].pack_forget()

        # Update WinUI 3 Navigation Indicator
        for m_id, item in self.sidebar_items.items():
            if m_id == module_id:
                # Active: hiện vạch chỉ báo xanh và nền active
                item["bar"].configure(fg_color=Theme.PRIMARY)
                item["row"].configure(fg_color=Theme.BG_SIDEBAR_ACTIVE)
                item["btn"].configure(text_color=Theme.PRIMARY, fg_color="transparent", hover_color=Theme.BG_SIDEBAR_ACTIVE)
            else:
                # Inactive: ẩn vạch chỉ báo
                item["bar"].configure(fg_color="transparent")
                item["row"].configure(fg_color="transparent")
                item["btn"].configure(text_color=Theme.TEXT_MAIN, fg_color="transparent", hover_color=Theme.BG_SIDEBAR_HOVER)

        # Update Header
        self.lbl_current_title.configure(text=f"{mod.icon}  {mod.title}")
        self.lbl_current_desc.configure(text=mod.description)

        # Load / Show view
        if module_id not in self.module_views:
            view = mod.create_view(self.view_container)
            self.module_views[module_id] = view

        self.module_views[module_id].pack(fill="both", expand=True)
        self.active_module_id = module_id
        self.config.set("last_active_module", module_id)
        mod.on_activate()

    def _change_theme(self, mode):
        ctk.set_appearance_mode(mode)
        self.config.set("appearance_mode", mode)

    def _open_suite_dir(self):
        base_dir = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
        if os.path.isdir(base_dir):
            os.startfile(base_dir)

    def set_status(self, text, is_busy=False):
        self.lbl_status.configure(text=text)
        if is_busy:
            self.status_dot.configure(text_color="#F59E0B")
        else:
            self.status_dot.configure(text_color="#10B981")

    def show_toast(self, title, message="", bar_type="info", duration_ms=4000):
        self.infobar.grid()
        self.infobar.show(title, message=message, bar_type=bar_type, duration_ms=duration_ms)


class AppContext:
    def __init__(self, main_window, config_store):
        self._window = main_window
        self.config = config_store

    def show_status(self, text, is_busy=False):
        self._window.set_status(text, is_busy=is_busy)

    def show_toast(self, title, message="", bar_type="info", duration_ms=4000):
        self._window.show_toast(title, message=message, bar_type=bar_type, duration_ms=duration_ms)

    def log(self, text):
        print(f"[SuiteLog] {text}")
