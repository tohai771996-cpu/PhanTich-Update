# HT.PrecastModel — Precast Model Detailing (C# Native Revit Add-in)

Add-in C# native (`.NET Framework 4.8`, single-DLL ~140 KB, zero external NuGet runtime dependencies) chuyển đổi và nâng cấp toàn diện từ `Precast Model.pushbutton` (pyRevit):

- **6 nhóm cấu kiện Precast:** Grout Tube, Void Tube, Top Lifter, Edge Lifter (Left/Right/Both), Ferrule (Recess/Rebate), Bracing (`PROP HEIGHT`).
- **Tường thẳng & Tường cong (`Arc Wall` / `CylindricalFace`):**
  - Tự tính chiều dài cung thực tế theo đúng mặt Host đang chọn ($L_{\text{face}} = R_{\text{face}} \cdot |\Delta\theta|$).
  - Tự động hiệu chỉnh góc xoay `BasisX` sau khi đặt (khắc phục lỗi xoay ngang 90° của Revit API trên `CylindricalFace` với `refDir = +Z`).
  - Tự động phát hiện & bắt **Ferrule** vào mặt đáy rãnh **Rebate** (`Auto-snap Ferrules → Rebate`).
- **Live Preview 3D Real Model & 2D Shop Drawing:**
  - **Tab `3D Real Model`:** Trích xuất Mesh 3D thật của tường, Recess và 6 Family từ Revit (`Viewport3D`, 60fps Orbit/Pan/Zoom), thanh trượt **Concrete X-Ray**, nút **Real Material ↔ Color-Coded**, và **chọn trực tiếp mặt Host Face trên 3D** (`Pick Face` hoặc `Ctrl + Click` + mũi tên pháp tuyến 3D).
  - **Tab `2D Dimensions`:** Chiếu trực giao 1:1 (tường thẳng) hoặc trải phẳng cung tròn (tường cong) kèm CAD Dimensions chuẩn Shop Drawing (gạch chéo 45°, witness lines, nhãn nền trắng căn giữa, ký hiệu CG chia 4 góc, Zoom/Pan đồng bộ).
- **Tương thích cấu hình:** Dùng chung `%APPDATA%\HT_Tool\Precast_Model.json` với bản pyRevit.

---

## 1. Cài đặt nhanh trên máy công ty (KHÔNG cần cài .NET SDK)

1. Kéo code mới nhất từ GitHub:
   ```powershell
   git fetch origin
   git checkout gemini/precast-model-csharp
   git pull
   ```
2. Mở thư mục `RevitAddins\HT.PrecastModel\release\Revit2024\` và **chạy đúp file `Install_Revit2024_NoSDK.bat`** (tự copy `HT.PrecastModel.dll` và `HT.PrecastModel.addin` vào `%APPDATA%\Autodesk\Revit\Addins\2024\`).
3. Mở **Revit 2024** (chọn **Always Load** khi có thông báo bảo mật) → vào tab **`HT Tool C#`** → bấm **`Precast Model`**.

---

## 2. Tiếp tục phát triển & Hot-Reload (KHÔNG cần đóng Revit)

Yêu cầu: cài `.NET 8 SDK` (`winget install Microsoft.DotNet.SDK.8`).

```powershell
# Chạy toàn bộ 29 Unit Tests
dotnet test RevitAddins\HT.PrecastModel\HT.PrecastModel.sln -c Release

# Đóng gói bản Release + copy vào release\Revit2024\
powershell -ExecutionPolicy Bypass -File RevitAddins\HT.PrecastModel\scripts\package_release.ps1

# Cài đặt trực tiếp vào Revit 2024
powershell -ExecutionPolicy Bypass -File RevitAddins\HT.PrecastModel\scripts\install_revit2024.ps1

# Build nóng Hot-Reload (không cần đóng Revit)
powershell -ExecutionPolicy Bypass -File RevitAddins\HT.PrecastModel\scripts\hot_build.ps1
```

Trên thanh Ribbon tab **`HT Tool C#`** đã tích hợp sẵn nút **`Reload C#`** (và bản pyRevit tương đương nằm trong `pyrevit_hotreload/`): sau mỗi lần sửa code C#/XAML, chỉ cần bấm **`Reload C#`** trong Revit là tự rebuild và mở bản mới nhất trong ~1 giây.
