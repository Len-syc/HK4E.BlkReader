# HK4E.BlkReader

HK4E.BlkReader 是一个 C# 库，用于从《原神》客户端的原始 BLK 文件中按需读取 AssetBundle 包内数据和容器内文件。

支持单次读取、批量预读和内存缓存。批量读取时，库会合并重复请求，按 BLK 文件分组，并按请求顺序返回可独立打开的只读数据流。

## 版本与输入

| 客户端 | 本地读取器 | 请求键 | 返回内容 |
| --- | --- | --- | --- |
| CB1.2.0 · 267001 | MemberReader | 成员名或可唯一解析的路径 | 包内数据流 |
| 0.7.1 | Reader071 | 数字包 ID 或资源路径 | 包内数据流 |
| 2.8.50 | Reader2850 | 文件 ID 或唯一文件名 | 容器内文件数据流 |
| 3.4.0 | Reader340 | 文件 ID 或唯一文件名 | 容器内文件数据流 |

同一数字在不同版本中可以指向完全不同的内容。每个读取会话只绑定一个版本和一份索引。CB1.2.0 的覆盖范围限于 MemberReader 已收录的成员。

## 批量读取策略

- **0.7.1** 按目标包数量选择逐包读取或整块枚举。命中至少 3 个包且覆盖该块八分之一，或命中至少 12 个包时，使用整块枚举。
- **2.8.50 和 3.4.0** 以容器为单位判断密度。同一容器内的多个文件只加载一次容器。
- **CB1.2.0** 沿用成员接口，合并重复成员，同块请求顺序执行。
- **所有版本** 使用受限并发和按字节计量的 LRU 内存缓存。缓存预算只限制保留的数据流内容，调用方持有的数据、索引和临时缓冲区另计。

## 快速开始

安装 .NET 8 SDK 或兼容的新版本，在仓库根目录运行离线测试。测试使用合成数据，无需 Unity 或客户端。

```powershell
dotnet run --project tests/BlkReader.Tests -c Release
```

运行真实数据检查前，在 `local/<读取器名>/` 放入对应版本的 `Bin/` 和 `Data/`，并在本机配置原始数据目录。各版本可独立使用。

```powershell
dotnet run --project tools/Probe -c Release -- 2.8.50
```

可将 `2.8.50` 换成 `cb1.2.0`、`0.7.1` 或 `3.4.0`。检查程序逐字节比较单次读取、首次批量读取和重复读取的结果，输出耗时、读取次数、缓存命中数和缓存字节数。小批次首次读取可能比直接读取慢。

## C# 示例

下面的示例使用 2.8.50 的文件 ID。运行目录为仓库根目录，项目引用 `src/Adapters` 和本机 Reader2850 程序集。

```csharp
using HK4E.BlkReader;
using Hk4e.Assets.Reader2850;

var reader = Reader2850.OpenOriginal("local/Reader2850/Data");
var session = new ReadSession(Adapters.From(reader), cacheBytes: 64L << 20, parallelism: 2);
await session.PrefetchAsync(new[] { "1", "2" });
var files = await session.ReadAsync(new[] { "2", "1", "2" });
using var stream = files[0].OpenRead();
```

`ReadAsync` 保留请求顺序和重复项。`PrefetchAsync` 每批最多处理 64 个键，支持在批次之间取消。默认缓存为 64 MiB，默认最多并行处理两个分组。`ClearCache()` 释放会话保留的缓存引用。

## 仓库范围

Git 仅跟踪调度库、版本适配代码、测试和文档。`local/` 下的版本工具、索引、二进制文件和路径配置由使用者自行提供。请只使用你有权访问的数据，提交问题时请移除本机路径和资源内容。
