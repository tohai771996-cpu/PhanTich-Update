# -*- coding: utf-8 -*-
"""
base_module.py - Lớp cơ sở trừu tượng (Interface) cho mọi Module mở rộng trong HPCE Engineering Suite.
Mọi tính năng mới phát triển sau này chỉ cần kế thừa lớp này.
"""

class BaseModule:
    """
    Lớp cơ sở chuẩn cho tất cả các tính năng (Plugins).
    
    Quy ước thuộc tính:
        module_id (str): Mã định danh duy nhất (vd: 'pdf_overlay')
        title (str): Tên hiển thị trên menu Sidebar (vd: 'So Sánh Bản Vẽ')
        icon (str): Icon hoặc Emoji đại diện (vd: '📑')
        description (str): Mô tả ngắn gọn tính năng
        order (int): Thứ tự ưu tiên hiển thị trên Sidebar (số nhỏ xếp trước)
    """
    module_id = "base_module"
    title = "Tính năng cơ sở"
    icon = "📦"
    description = "Mô tả tính năng"
    order = 100

    def __init__(self, app_context):
        """
        Khởi tạo module với ngữ cảnh ứng dụng (app_context).
        app_context cung cấp:
            - app_context.config: Quản lý cấu hình chung (lưu/đọc json)
            - app_context.show_status(text): Cập nhật thanh trạng thái dưới đáy app
            - app_context.log(text): Ghi log vào hệ thống
        """
        self.ctx = app_context
        self.view_frame = None

    def create_view(self, parent):
        """
        Phương thức bắt buộc cài đặt ở lớp con.
        Nhận vào parent (CTkFrame) và trả về một Frame chứa toàn bộ giao diện của module đó.
        """
        raise NotImplementedError("Mỗi Module con bắt buộc phải cài đặt phương thức create_view(parent)")

    def on_activate(self):
        """Được gọi tự động khi người dùng click chuyển sang tab này"""
        pass

    def on_deactivate(self):
        """Được gọi tự động khi người dùng rời khỏi tab này"""
        pass
