# Handoff — HT.PrecastModel C# Add-in (Precast Model + Auto Dim Pro + Shop Drawing Pro)

- **Ngày:** 2026-12-31
- **Nhánh Git:** `gemini/precast-model-csharp`
- **Chủ trì:** Gemini / Antigravity

## 1. Task
1. Nâng cấp **Precast Model (C#)**: hỗ trợ pick bề mặt host Ferrule trực tiếp (không cần rebate), tính chiều dài/cao bề mặt và tự động bố trí Ferrule.
2. Nâng cấp **Dynamic Ribbon Sync + Reload C#**: nút Reload hiển thị và nạp nóng cả tool mới lẫn tool đã cập nhật (không cần tắt/mở Revit).
3. Xây dựng **Auto Dim Pro (C# Native)**: Live Preview WPF, hỗ trợ phân loại mặt tách rebate, Dummy Joint đứng & ngang (Red Dim), Wall Recess & Stepped Ferrule-in/outside-Recess.
4. Xây dựng **Shop Drawing Pro (3-Tab Modeless C# Native Studio)**:
   - Tab 1 (`LayoutOnly`): Sheet + Assembly Detail Views (3D Wall-Frame) + Schedules (tên, Header, ViewTemplate, bề rộng cột, MaterialTakeoff) + Legends + TitleBlock full params + CropView chuẩn gốc.
   - Tab 2 (`SheetAndAutoDim`): Tab 1 + chạy thẳng Engine `Auto Dim Pro` trên `PLAN` + Resync Viewport.
   - Tab 3 (`FullClone`): Tab 1 + port 100% quy tắc `Clone Shop Drawing 3.0` (Universal Dimension Blueprint H/V/DIAG/ANGULAR/DETAIL_CURVE/FILLED_REGION, `:CUT_EDGE` filter, `N@S=L`, Dim Text & Offset, Spot Elevations, Independent Tags + `LeaderElbow`, 2D/DB.Group 9-Zone + `v_step_anchors`, Clean Existing + Smart Rollback per-view, Flip 180°, Top-anchored `PLAN` & absolute `LabelSheetX/Y`).

## 2. File đã tạo / sửa
- `RevitAddins/HT.PrecastModel/src/HT.PrecastModel/App.cs`, `HT.PrecastModel.csproj`
- `Commands/`: `PrecastModelCommand.cs`, `ReloadCSharpCommand.cs`, `AutoDimProCommand.cs`, `ShopDrawingProCommand.cs`
- `Core/Models/PlacementPlan.cs`, `Core/Services/CurvedWallMath.cs`, `Core/AutoDim/*`, `Core/ShopDrawing/*`
- `Revit/`: `PrecastPlacementService.cs`, `RevitMeshExtractor.cs`, `AutoDim/*`, `ShopDrawing/*`
- `UI/`: `PrecastModelWindow.*`, `Real2DPreviewControl.*`, `Real3DPreviewControl.*`, `Scene3DBuilder.cs`, `AutoDim/*`, `ShopDrawing/*`
- `Resources/`: `auto_dim_icon.png`, `shop_drawing_icon.png`
- `tests/HT.PrecastModel.Tests/`: `CurvedWallMathTests.cs`, `AutoDimLayoutEngineTests.cs`, `ShopDrawingMathTests.cs`
- `scripts/`: `hot_build.ps1`, `install_revit2024.ps1`, `package_release.ps1`
- `release/`: `Revit2024/`, `Revit2025/`, `Revit2026/`
- `docs/specs/004-auto-dim-pro-csharp.md`, `docs/specs/005-shop-drawing-studio-csharp.md`

## 3. Quyết định & lý do
- Dùng **Modeless WPF + `IExternalEventHandler`** cho `Shop Drawing Pro` để kỹ sư xoay/zoom/chọn trực tiếp trên Revit trong lúc cửa sổ tool đang mở.
- Port toàn bộ 6 Engine của `Clone Shop Drawing 3.0` sang C# thuần kết hợp giữ các ưu điểm C#: copy 2D theo từng solo/cluster (chống tráo index `CopyElements`), neo `PLAN` theo đỉnh `Outline.MaxY` (chống tụt đè lên `SECTION A`), kiểm tra `minRequiredSegments` (chống Revit nuốt ref `[105, 105]` thành `[210]`).

## 4. Bằng chứng
- Unit Tests: `dotnet test` -> **44/44 PASS** (`HT.PrecastModel.Tests`).
- Build đa phiên bản Revit: **0 Warning / 0 Error** trên Revit 2024 (`net48`), Revit 2025 & 2026 (`net8.0-windows`).
- Kiểm chứng live MCP Revit 2024:
  - `Auto Dim Pro`: `TL5-CP010` (23 dims/spots), `PLAN - L1P010` (22 dims/spots).
  - `Shop Drawing Pro` Tab 3 (`L1P016 -> L2P016`): **5.0s**, `58 2D`, `22 Dim` (17 `PLAN` gồm `[105, 105]`, 4 `SECTION A` gồm `[100, 100]` & `Group 37` lệch `0.00 mm`, `B` `[15, 200]`, `REO` có `300 TYP`), `2 Spot`, `CropView` & `View Title` chuẩn không đè nhau.

## 5. Vấn đề mở
- Chưa merge nhánh `gemini/precast-model-csharp` vào `main` (chờ người dùng tiếp tục hoàn thiện và chốt bản cuối trên máy ở nhà).
- Các file `.rfa` / `.dxf` / `HPCE SD.extension` / `docs/ht_tools_guide` chưa tracked ở thư mục gốc được giữ nguyên ngoài commit này để tránh đẩy nhầm rác.

## 6. Việc tiếp theo trên máy ở nhà
1. Pull nhánh mới nhất:
   ```powershell
   git fetch origin
   git checkout gemini/precast-model-csharp
   git pull origin gemini/precast-model-csharp
   ```
2. Build & nạp nóng vào Revit (2024):
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\RevitAddins\HT.PrecastModel\scripts\hot_build.ps1 -RevitYear 2024
   ```
3. Test thêm Tab 3 trên các dạng tấm đặc thù khác (tấm có lỗ cửa mở, tấm vát cạnh `AngularDimension`, cột có vai bậc) để tiếp tục tinh chỉnh nếu cần.
