# Rimzh Auto Alpha1.0.0

新成员请先阅读[安装和连接说明](docs/QuickStart.md)。首次启动时选择自己负责的本地项目。只分发 `dist` 中的发行压缩包，本机的 `data`、`backups`、`settings.json` 和 `tmp` 均须留在本机。开发者可在完成两个项目的 dotnet restore 后运行 `tools/Package.ps1` 生成干净的压缩包。

Windows 本地汉化工作台。双击 `release\Rimzh.exe`，保留项目根目录的 `settings.json` 和 `data`。需要 .NET 10 Desktop Runtime、Windows 自带的 WinSQLite 和 PATH 中的 Git。VS Code 可选。无需启动游戏或安装 Extract Translation。

[下载 Alpha1.0.0 Windows x64 发行包](https://github.com/Aki-qiu/Rimzh-Auto/releases/tag/Alpha1.0.0)

## 第一次使用

没有现成的汉化项目也可以直接保存空项目列表，再点「新建汉化包」。[建包与自定义模板](docs/QuickStart.md#新建汉化包)介绍了从原作提取、分版本目录、独立命名与描述模板。模板库初始留空，每个成员按自己的语言和署名习惯填写。

1. 启动后自动本地扫描。点击「检查 Steam 更新」获取公开更新时间。等 Steam 完成下载后重新扫描。扫描只更新工具的索引和报告，不改 Mods。可以在「版本与语言」开启窗口运行期间每 60 分钟检查一次，默认关闭。
2. 选中一个汉化包，切到「原文变更」。界面会并排显示旧原文、新原文和另一种语言的译文。已有翻译同样会被检查。第一次扫描优先用相邻 EN 注释，无注释的键从首次采集起跟踪。旧注释不准确可能带来误报。
3. 切到「可提取」，点击「预览提取」。可选择只处理选中行或当前筛选中的所有可提取行。「批量预览」按项目逐一确认。预览中核对实际路径和 XML 差异，关闭即取消。**确认应用后会直接写入对应的本地汉化 Mod 文件夹。**
4. 自动提取给缺失的键添加 EN 注释和 TODO。已有译文原样保留，只更新可识别的旧 EN 注释。无注释也会跟踪变更。提取、普通保存和 Git 提交都不会消除未复核的原文变更。疑似改键或废弃只供核对，不自动删除旧键。
5. 翻译完成后用「检查」核对 XML、占位符、标签和待办。再用「Git 差异与提交」按文件选择本次需要记录的更改。
6. 选中汉化包，点「上传创意工坊」。本地预览后再连接 Steam，核对账号和依赖增删，最后确认提交。监控、扫描、提取和 Git 提交都不会触发上传。详见[发布说明](docs/QuickStart.md#上传创意工坊)。

## 工坊发布与构建

发布使用游戏附带的 Steamworks.NET 和 steam_api64.dll。后台进程在本机游戏目录加载它们，确认 App ID 为 294100，使用已登录的 Steam 客户端。工作台无需账号密码或 API 密钥。项目归属、关联项目与可见性通过 [ISteamUGC](https://partner.steamgames.com/doc/api/ISteamUGC) 读取。工坊草稿语言按 [Steam API 语言代码](https://partner.steamgames.com/doc/store/localization/languages) 独立保存，游戏内自定义语言仍可随包发布。

构建需要本机 RimWorld 附带的 com.rlabrecque.steamworks.net.dll。非默认安装可在构建前设置环境变量 `RimWorldDir` 为游戏目录，或为 dotnet publish 传入 `-p:RimWorldDir="D:\SteamLibrary\steamapps\common\RimWorld"`。团队压缩包不会包含 Steam 库文件。运行时按各成员自己的 steamapps 设置查找。

离线检查可运行 `dotnet release\Rimzh.dll --steam-probe` 核对库加载与导出函数，或 `dotnet release\Rimzh.dll --workshop-preview` 核对已管理项目的隔离清单。追加 `--mod 项目ID` 可列出该项目所有入包路径。两者均不会初始化 Steam 或发起发布。自动化测试使用临时目录和模拟工坊。

## 两种编辑方式

- **内置编辑器**。在「全部文本」可找到已经翻译的键。Ctrl+F 搜索，F8 下一条，Ctrl+S 写入文件，Ctrl+Enter 保存并确认当前条目。草稿在当前窗口内按项目、原模组、版本、语言和键区分。切换筛选或语言时保留，顶部「草稿」可复制或放弃未保存内容。关闭窗口前请保存。
- **VS Code**。在「项目与 Git」连接一次，然后用 VS Code 打开任一已连接汉化包的整个文件夹。Ctrl+Shift+G 查看本地变更，源代码管理图中选择所有引用或对应的 rimzh 快照标签。先保存外部修改再进行提取。「VS Code 定位」打开实际译文所在行，尚无文件时打开项目目录。「文件差异」比较最近一次提取的结果与当前文件，尚未提取时参考上次编辑前的版本。只改右侧实际文件。
- **可读的 XML**。提取、刷新、编辑和导出时，规则逐行判断。箭头和大于号直接写入，例如 `<li>introLetterLabel->赔偿方案已获接受</li>`。只有正文含 `<`、`&` 或 `]]>` 时才使用 CDATA。规则编辑器按原文校验条件和顺序，未选中的键不会因格式调整被重写。
- 工作台监听当前项目的 XML 保存事件。修改同一键会阻止覆盖并提示核对，修改其他键后刷新可合并。切换项目或外部批量修改后可点「本地扫描」。VS Code 能直接改动受保护的旧版本文件，编辑前请核对路径。Ctrl 或 Shift 多选后点「确认所选」可单独复核已有译文，按语言更新原文基准。确认废弃不会删除 XML。
- 项目上的缺译和变更按原模组和键去重。简中、繁中各缺同一个键时计为一个缺译，明细则是两行。缺译包含 TODO。受保护行有具体原因，不能在工作台直接覆盖。

## 版本与语言

- 默认检查 1.7，可同时选择多个版本。遵循 LoadFolders.xml 和原模组的版本目录。共享文本优先使用 `Languages\ChineseSimplified` 和 `Languages\ChineseTraditional`，分版本文本对应如 `1.7\Languages\ChineseSimplified`。保留已有语言目录名及加载映射。一个项目可能同时含有共享和独立内容。
- 若 1.7 正借用 1.6 文件，或分版本原文对应共享译文，先用「建立版本」检查复制计划。需要时同时预览 LoadFolders.xml 变动。只在确认后建立新目录并保留原有文件。继承会复制旧目录中的全部语言。目标版本目录已存在、含未知映射或资源混排时可能需要人工拆分。不会自动改 About.xml 中声明的支持版本。
- 目标语言默认启用简繁中文。列表从游戏 Core 的语言包和目录读取，English 用作原文。可按包覆盖语言选择。自定义语言每行填写 `目录ID = 显示名` 或 `目录ID = 显示名 = 现有目录别名`，例如 `MyChinese = 组内中文 = ChineseTeam`。停用时取消勾选，文件保留。新增目录需要游戏有相应的语言支持。

## Git、复核与恢复

- 本机验证发现 RimWorld 1.7.5041 会将隐藏和普通 .git 文件复制进上传暂存目录。工具将指针放在 `data/v2/links/<工坊ID>/.git`，通过 VS Code 默认用户的 git.path 指向本机入口。入口只为已登记且目录和工坊 ID 同时匹配的汉化包指定 GIT_DIR 与 GIT_WORK_TREE，其他项目转给原 Git。这个设置不影响外部终端。VS Code 用 index，工作台用 rimzh.index。接入已有仓库不会把未提交改动变成基线。
- 可用 `--connect-code` 或 `--disconnect-code` 连接或断开。断开后保留仓库。核查上传时，可在本机的 PowerShell 7（.NET 10）执行 `./tools/Check-Workshop.ps1`。脚本仅调用当前安装游戏的离线复制方法，在 tmp 生成两套副本，将清单保存在 data/v2/workshop-audit。游戏更新后，请重新核实该方法和上传路径是否有变化。

- 每个汉化包使用独立外置仓库 `data\v2\repositories\<汉化工坊ID>.git`。真实 Mod 是工作目录，包内不放 .git。初次建立 main 基线。每次应用前后分别记录 B 和 E 快照，可在「历史与撤销」查看前后差异。用户选择的文件提交到 main。外部手工编辑在下一次采集时进入快照，不会逐次记录 VS Code 的每一次保存。
- 写入前核对扫描指纹，按文件替换并校验。撤销也须先预览，遇到后续修改保护整个批次。中断后请在「历史与撤销」查看写入中或待恢复批次。撤销恢复文件，不重置单独确认过的复核记录。
- 建议整体备份 `data\v2`、`settings.json` 和真实 Mods。review.sqlite 保存复核状态，sources 保存英文索引，batches 保存写入记录，preferences.json 保存界面设置。latest.txt 指向最近的全量扫描。reports 下的 XML 是审阅草稿，直接覆盖 Languages 可能造成重复键。版本 1 的 data/history 和原始 review.sqlite 保留，首次扫描会复制旧复核库。

## 扫描范围与限制

- 工作台识别带有 About/PublishedFileId.txt 的本地汉化包，以及在本机创建并登记于 settings.json 的 LocalPacks。新包使用独立的本地 ID，首次发布后也沿用这个 ID 追踪 Git 和复核记录。请保留原文件夹名和 packageId。项目发现不会枚举已从本机删除的发布项。
- 点击左侧「排除文件夹」可跳过非汉化项目或同一工坊 ID 的多余副本。列表包括没有工坊 ID 的目录。按 Mods 下的一级文件夹全名匹配，不区分大小写，支持中文、空格和方括号。目录改名后需要重新选择。勾选后「保存并扫描」，要恢复则在「只看已排除」中取消勾选并保存。
- 每份安装的 `settings.json` 单独保存 `ExcludedFolders`，例如 `"ExcludedFolders": ["我的测试模组", "Sample - 副本"]`。文件夹排除优先于工坊 ID 白名单 `Managed` 与排除项 `Exclude`。恢复后仍受这两项限制。该设置适用于工作台、命令行扫描和 Git 入口，不影响游戏加载、Steam 订阅或已有 Git 历史。
- 普通包读取 About.xml 的 modDependencies。Sources 以汉化工坊 ID 为键覆盖默认关系，格式为 PackageId@原作工坊ID。Biomes、Epochs、SmallFurs 保持可选加载，Cherry Picker 保持替代版本兼容并保护写入。未安装或包 ID 不匹配时只查工坊状态。部分映射参考 [RimSort 公开索引](https://github.com/RimSort/Steam-Workshop-Database)、[SmallFurs 工坊页](https://steamcommunity.com/sharedfiles/filedetails/?id=3373314354) 和 [GiTS 原作页](https://steamcommunity.com/sharedfiles/filedetails/?id=3352838918)。
- 联网向 [Steam GetPublishedFileDetails](https://partner.steamgames.com/doc/webapi/ISteamRemoteStorage#GetPublishedFileDetails) 提交原作工坊 ID。工坊时间包括非文本更新。离线使用 appworkshop_294100.acf 和最近缓存。等待下载的来源暂停提取。只有本地原模组文件可用于判断文本内容。
- 支持静态 Keyed、显式 DefInjected、常见 Def 字段及部分已有译文提示的字段。Strings 仅对照和外部编辑。未执行 DLL、游戏运行时补丁、完整继承树或所有条件逻辑。列表路径、疑似废弃、标签和占位符提示需要人工核对。检查通过后仍建议进游戏验证。

## 命令行与复验

可在 settings.json 中用可选字段 `OfflineSteamApps` 指定另一处 SteamCMD 的 steamapps 目录。扫描优先使用本机创意工坊，缺少原作的 About.xml 时才尝试同一工坊 ID 且 packageId 匹配的离线副本。报告会标明副本来源。离线副本需自行更新，工具不会代为订阅。

比对身体部位、生命阶段和组件时，工具会根据原作定义查找各语言已有的命名字段。无法唯一匹配时保留序号，不靠英文相同就合并译文。

在根目录用 PowerShell 执行。下列扫描、预览和检查不写真实 Mods。预览生成的 before 和 after 在 data/v2/plans 下。仅在核对并决定写入后，才使用 `dotnet .\release\Rimzh.dll --apply 计划ID`。输入或输出变化后计划失效。

```powershell
dotnet .\release\Rimzh.dll --scan --online
dotnet .\release\Rimzh.dll --scan --versions 1.6,1.7 --languages ChineseSimplified,ChineseTraditional
dotnet .\release\Rimzh.dll --preview --mod 3610403738 --version 1.7
dotnet .\release\Rimzh.dll --preview --mod 2063188240 --migrate
dotnet .\release\Rimzh.dll --audit --mod 3771914705
dotnet .\release\Rimzh.dll --test
dotnet .\release\Rimzh.dll --ui-test
dotnet publish -c Release -o release
```

`--init-git` 为发现的包初始化外置 Git 仓库。`--rehearse` 在 tmp 下复制当前项目集进行双版本、提取、迁移及撤销演练，断言依赖本机特定版本的模组数据。更新后的模组内容可能改变预期数目。
