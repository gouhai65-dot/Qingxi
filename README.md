[![直接下载轻息 2.1.0 EXE（Windows 11 x64）](./docs/download-windows.svg)](https://github.com/gouhai65-dot/Qingxi/releases/download/v2.1.0/Qingxi-2.1.0-win-x64.exe)

**轻息 2.1.0** · 免安装 · 293 KB · [版本说明与 SHA-256 校验值](https://github.com/gouhai65-dot/Qingxi/releases/tag/v2.1.0)

# <img src="./Light.png" width="32" alt=""> 轻息 Qingxi 2.1

轻息是 Windows 11 上的后台应用调节工具。内存持续紧张时，它会分批整理空闲进程的工作集。后台应用持续占用 CPU 时，它会调整调度策略，切回该应用时恢复原设置。其他应用可以保持打开，无需最小化或逐个勾选。

使用 C# 和 WPF 开发，面向 64 位 Windows 11 和 .NET Framework 4.8 系列。普通用户权限即可运行，无需安装服务、联网或设置开机自启。

![轻息 2.1 主窗口，使用模拟应用和负载数据](./docs/preview.png)

*上图是模拟数据预览。实际界面显示你电脑上的应用和用量。*

## 2.1 新功能

- **减少重复整理**。约 30 秒后再次检查工作集。如果已回到原来的 80%，这个进程的整理间隔就从 5 分钟延长到 30 分钟。
- **保留重要任务**。点击「排除」即可长期保护某个应用。搜索框可以按名称或状态筛选，例如输入「音频」或「排除」。筛选仅影响显示。
- **按需设置**。在「调节设置」里把内存阈值设为 75% 至 95%，单独开启内存整理或 CPU 降载，或只关闭 CPU Sets。手动和自动调节都遵守功能开关。
- **减少误调**。刚离开前台的应用有约 12 秒保护，点击「立即减压」也会跳过。新开浏览器标签页不会打断其他进程的采样。接近空闲的应用不会因为一次手动操作就被降低 CPU 优先级。
- **托盘定时暂停**。右键托盘图标可暂停 15 分钟。托盘中负载较低时减少采样，暂停且没有待恢复的 CPU 设置时停止后台扫描。

## 快速开始

[下载 Windows 11 x64 便携版](https://github.com/gouhai65-dot/Qingxi/releases/download/v2.1.0/Qingxi-2.1.0-win-x64.exe)，双击 `Qingxi-2.1.0-win-x64.exe` 即可开启自动调节。此版本未进行数字签名。

如果正在运行 2.0，请先在旧版托盘菜单选择「退出并恢复 CPU」，再启动新版。两个版本共用单实例锁。2.0 的排除名单只存在内存中，升级后请重新排除重要应用。

### 从源码编译（可选）

[下载源码 ZIP](https://github.com/gouhai65-dot/Qingxi/archive/refs/heads/main.zip) 并解压，在包含 `build.ps1` 的目录打开 PowerShell。也可以使用 Git 克隆本仓库。

~~~powershell
.\build.ps1
.\QingXi2.exe --monitor
~~~

以上命令先编译，再以**仅监测**模式启动。点击「继续调节」即可开启自动模式。直接双击生成的 `QingXi2.exe` 默认开启自动模式。自行编译的程序没有数字签名。

## 使用

- 打开程序后默认启动自动调节。正常使用其他应用即可，无需关闭、最小化或逐个选择。初始观察约 12 秒。点击「立即减压」可主动分析一次，在第二次采样后可用。
- 应用右侧的「排除」会撤销已有 CPU 调整，并按程序完整路径保存排除规则。更新或移动应用后如路径改变，请重新排除。即使程序未打开，也可在「调节设置」中取消排除。「暂停调节」会恢复已有 CPU 调整并暂停新操作。
- 最小化轻息会将它收起到通知区域。双击托盘图标或再次启动可打开主窗口。关闭主窗口时，轻息会尝试恢复它调整过的 CPU 设置。若强制结束轻息，可能需要重新打开受影响的应用。已移出工作集的页面由 Windows 按需读回。
- 「调节记录」按时间显示本次运行中最近的 80 条事件。采样和记录关闭后清空。只有修改设置或排除名单才写入 `%LOCALAPPDATA%\QingXi\preferences-v1.xml`。如果设置文件损坏，轻息会暂停调节并提示核对。

## 调节规则

1. 主窗口约每 2 秒采样一次。托盘低负载且前台事件可用时约每 4 秒采样。前台切换时通过 Windows 前台事件恢复目标应用及其同程序子进程，采样时再次核对。跳过关键系统进程、活跃音频所属进程组、合计读写达到 4 MiB/s 的进程组及无法确认身份的进程。无法读取音频状态时暂停新操作。仅查询音频会话元数据，不采集声音。
2. 物理内存占用连续 3 次达到设定阈值（默认 85%）才会自动整理。按工作集大小处理已离开前台且 CPU 活动很低的进程，每批最多 3 个，间隔至少 30 秒。自动目标的工作集至少 64 MiB。每个已整理进程在本次运行中至少冷却 5 分钟。手动每批最多 10 个，最低 32 MiB，同样遵守单进程冷却。不会清空全机待机缓存。
3. 后台应用连续 3 次占整机 CPU 至少 5%，或整机达到 65% 时该应用至少 1%，尝试降低普通优先级并启用 EcoQoS。连续 3 次整机达到 75% 且该应用达到 15% 时，尝试使用 CPU Sets 将默认调度收窄到约四分之一的逻辑处理器。限于符合条件的 8 线程以上单处理器组设备，尊重已有自定义 CPU 设置。压力解除后约 30 秒自动撤销。
4. 立即减压可跳过观察期和全机阈值，对占整机 CPU 达 1% 的合格后台应用尝试 2 分钟降载，对占用达到 15% 的后台应用短时使用 CPU Sets。切回前台、暂停、排除或正常退出将提前恢复。工具使用原进程句柄，仅恢复仍处于本工具设置值的项目。
5. 整理后会在下次有效采样和约 30 秒后复测工作集。后一次达到整理前的 80% 时，该进程从本次整理起冷却 30 分钟。冷却按进程 ID 和创建时间识别。工作集含共享内存，数值下降不能等同于实际释放量。整机可用内存还受其他进程影响。再次访问时用量可能回升、出现短暂停顿。CPU 调节主要改善前台应用获得计算资源的机会，可能减慢后台任务，也不能保证整机 CPU 百分比下降。
6. 仅处理能识别窗口或属于指定常见托盘应用的进程，同程序按完整路径归组。新启动的进程会在后续采样重新评估。程序无法识别所有后台工作，重要转码、同步和计算任务可单独排除。

## 许可证与来源

本项目使用 [MIT 许可证](./LICENSE)。第三方代码保留其原始许可声明。

前台监听代码 [Focus.cs](./Focus.cs) 改编自 [EnergyStar 的 HookManager](https://github.com/imbushuo/EnergyStar/blob/18872289ac4de7d22208f1fc5b156abaa904dff8/EnergyStar/Interop/HookManager.cs)。原作者 Bingxing Wang 的[许可声明](./EnergyStar-LICENSE.txt)也嵌入可执行文件，可在「使用说明」中查看。

自动内存策略独立实现，设计参考 [Mem Reduct 的阈值和冷却逻辑](https://github.com/henrypp/memreduct/blob/f5e193088cc118878d2b015060810b9d4811f2d4/src/main.c#L673-L697) 和 [WinMemoryCleaner 的排除列表与工作集处理](https://github.com/IgorMundstein/WinMemoryCleaner/blob/7e63176491cd673f56ae6ba91bbd0c131918c3b3/src/Service/ComputerService.cs#L710-L749)。未复制这两个项目的代码，也不需要下载它们的二进制文件。

Windows 接口说明见 [CPU Sets](https://learn.microsoft.com/windows/win32/procthread/cpu-sets)、[EcoQoS](https://learn.microsoft.com/windows/win32/api/processthreadsapi/nf-processthreadsapi-setprocessinformation) 和 [工作集](https://learn.microsoft.com/windows/win32/memory/working-set)。

## 开发与验证

构建脚本调用 Windows 的 Framework64 编译器，无需下载 NuGet 依赖。可通过 `-Output` 指定文件名。

~~~powershell
.\build.ps1 -Output '轻息2.exe'
~~~

可选集成测试请在 Windows 11 交互式桌面运行。测试用模拟压力和时钟驱动判断，只对自建的短时测试进程执行真实操作。BudgetCheck 另以两次约 450 毫秒并行运算检查 CPU Sets。该测试要求至少 8 个逻辑处理器、单处理器组、默认亲和性和足够的可用核心。

~~~powershell
$c = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $c /nologo /platform:x64 /optimize+ /codepage:65001 /out:QingXiFixture.exe Fixture.cs
& $c /nologo /platform:x64 /optimize+ /codepage:65001 /out:Checks.exe Checks.cs RateChecks.cs PreferenceChecks.cs Preferences.cs FollowUp.cs Native.cs Processes.cs Meter.cs Engine.cs Lease.cs Focus.cs CpuBudget.cs AudioGuard.cs
.\Checks.exe
& $c /nologo /platform:x64 /optimize+ /codepage:65001 /out:BudgetCheck.exe BudgetCheck.cs Native.cs CpuBudget.cs
.\BudgetCheck.exe
~~~

Preview.cs 使用虚构应用和模拟数据，离屏渲染 100%、125%、150% 三种比例的界面，检查主按钮宽度和搜索筛选。

~~~powershell
.\build.ps1 -Output Preview2.exe -Preview
.\Preview2.exe
~~~
