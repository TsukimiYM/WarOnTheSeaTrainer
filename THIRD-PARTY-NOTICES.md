# Third-Party Notices / 第三方组件声明

This repository and its release packages do **not** bundle or redistribute any third-party binaries, game assemblies, game assets, or decompiled game code. Users must supply their own legally obtained copy of *War on the Sea* and BepInEx. Any modified game assemblies or third-party mods installed by the user are likewise excluded from this repository and its release packages, and remain subject to the copyrights and terms of their respective rights holders.

本仓库及发行包**不包含、不分发**任何第三方二进制文件、游戏程序集、游戏资源或反编译代码。用户须自行准备合法获取的 *War on the Sea* 游戏本体与 BepInEx。用户自行安装的修改版游戏程序集及第三方模组同样不在本仓库及发行包内，其版权与使用条款由各自权利人决定。

---

## Compile-Time & Runtime Frameworks / 编译与运行时依赖框架

### BepInEx (5.4.23.6)
- **Project / 项目主页:** <https://github.com/BepInEx/BepInEx>
- **License / 开源协议:** GNU Lesser General Public License v2.1 (LGPL-2.1)
- **Usage / 用途:** Compile-time reference (`BepInEx.dll`) and runtime plugin loader; compatible with GNU GPL v3.0. / 编译期引用与运行时插件加载器，与 GNU GPL v3.0 兼容。

### HarmonyX (2.9.0) / Harmony
- **Project / 项目主页:** <https://github.com/BepInEx/HarmonyX>
- **License / 开源协议:** MIT License
- **Usage / 用途:** Compile-time reference (`0Harmony.dll`) and runtime IL/method patching library bundled with BepInEx; compatible with GNU GPL v3.0. / 随 BepInEx 提供的编译期引用与运行时补丁库，与 GNU GPL v3.0 兼容。

---

## Game & Compatibility Disclaimer / 游戏归属与兼容声明

- *War on the Sea* is a trademark/property of Killerfish Games. This project is an independent community-developed plugin with no affiliation, endorsement, or sponsorship from Killerfish Games or any third-party mod team.
- *War on the Sea* 及其相关权益归开发商 Killerfish Games 所有。本项目为独立开发的第三方社区插件，与 Killerfish Games 及任何第三方模组团队均无任何隶属、授权或背书关系。
- Retained internal plugin identifier (`TrainerDev`) and configuration/save keys exist solely for backward compatibility with existing user configurations and saves.
- 代码中保留的内部插件标识（`TrainerDev`）及既有配置/存档键仅用于向后兼容旧配置与存档。
