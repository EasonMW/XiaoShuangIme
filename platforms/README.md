# 跨平台系统级输入法接入指南

核心引擎 `ShuangpinIme.NativeLib` 通过 **.NET Native AOT** 编译为标准 C-ABI 动态库（无 .NET 运行时依赖），配合头文件 [`shuangpin_ime.h`](../src/ShuangpinIme.NativeLib/include/shuangpin_ime.h) 可直接接入各平台系统级 IME 框架：

## 1. Windows TSF (`ITfTextInputProcessorEx`)
```powershell
dotnet publish src/ShuangpinIme.NativeLib -c Release -r win-x64
# 产物: shuangpin_ime_core.dll
```
- 在 TSF COM DLL 的 `ITfKeyEventSink::OnKeyDown` 中调用 `spime_process_char` / `spime_select_candidate` / `spime_get_state_json`。
- 通过 `ITfContext::RequestEditSession` 将 `spime_select_candidate` 返回的 UTF-8 转为 UTF-16 写入目标应用。

## 2. macOS InputMethodKit (`IMKInputController`)
```bash
dotnet publish src/ShuangpinIme.NativeLib -c Release -r osx-arm64
# 产物: shuangpin_ime_core.dylib
```
- 在 Swift / Objective-C++ `IMKInputController.inputText(_:client:)` 中直接导入 `shuangpin_ime.h`。
- 使用 `client.setMarkedText` 显示 `preedit`，使用 `client.insertText` 上屏候选词。

## 3. Linux Fcitx5 (`fcitx::InputMethodEngineV2`)
```bash
dotnet publish src/ShuangpinIme.NativeLib -c Release -r linux-x64
# 产物: shuangpin_ime_core.so
```
- 在 `keyEvent(const InputMethodEntry&, KeyEvent&)` 中转发按键给 `spime_*`，通过 `inputContext->commitString(...)` 与 `CandidateList` 渲染候选框。
