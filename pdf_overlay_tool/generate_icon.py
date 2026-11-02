# -*- coding: utf-8 -*-
"""
generate_icon.py - Tạo file icon .ico đẹp mắt chuyên dụng cho PDF Overlay Tool
"""
from PIL import Image, ImageDraw, ImageFont
import os

def create_overlay_icon(output_path):
    size = 256
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)

    # Tọa độ sheet 1 (Bản cũ - Màu Đỏ)
    draw.rounded_rectangle([30, 20, 170, 210], radius=16, fill=(235, 75, 75, 230), outline=(190, 30, 30, 255), width=4)
    # Các dòng kẻ bản vẽ trên sheet 1
    for y in [60, 90, 120, 150, 180]:
        draw.line([55, y, 145, y], fill=(255, 255, 255, 180), width=4)

    # Tọa độ sheet 2 (Bản mới - Màu Xanh Cyan/Bluebeam) đè lên
    draw.rounded_rectangle([86, 46, 226, 236], radius=16, fill=(20, 110, 210, 230), outline=(10, 70, 160, 255), width=4)
    # Các dòng kẻ bản vẽ trên sheet 2
    for y in [86, 116, 146, 176, 206]:
        draw.line([111, y, 201, y], fill=(255, 255, 255, 180), width=4)

    # Vùng giao nhau (Huy hiệu Compare tròn ở góc)
    draw.ellipse([140, 140, 240, 240], fill=(255, 180, 0, 255), outline=(255, 255, 255, 255), width=5)
    # Vẽ biểu tượng 2 mũi tên đối xứng hoặc dấu so sánh
    draw.polygon([(170, 180), (190, 160), (190, 175), (210, 175), (210, 185), (190, 185), (190, 200)], fill=(40, 40, 40, 255))

    icon_sizes = [(256, 256), (128, 128), (64, 64), (48, 48), (32, 32), (16, 16)]
    img.save(output_path, format="ICO", sizes=icon_sizes)
    print(f"Icon generated at: {output_path}")

if __name__ == "__main__":
    icon_path = os.path.join(os.path.dirname(__file__), "app_icon.ico")
    create_overlay_icon(icon_path)
