# 模型瘦身：铁甲战士网络从 73 MB 到 39 MB

结论：**安装时默认装“权重存成 fp16”的模型（38.7 MB），效果和原来的 fp32 模型（72.9 MB）一样。** 想装原版就给安装脚本加 `-Fp32Model`。

## 试了什么

模型大部分体积是十几张 1024×1024 的词表（embedding），剩下是 Transformer 的权重。

| 做法 | 大小 | 标准答案一致（1,966 个多选项决策） | 每个决策（PolicyCheck 中位数） | 结论 |
|---|---|---|---|---|
| 原版 fp32 | 72.9 MB | 1,964 | 4.4 毫秒 | 基准 |
| **权重存 fp16，计算还用 fp32** | **38.7 MB** | **1,964** | 4.5 毫秒 | **采用** |
| 词表按行存 int8、其余权重 fp16 | 28.3 MB | 1,955 | 4.4 毫秒 | 不采用（见下） |
| onnxruntime 动态 int8（只量化词表） | 41.5 MB | 1,943 | 4.4 毫秒 | 不采用 |
| onnxruntime 动态 int8（矩阵乘） | 53.3 MB | 1,905 | 2.3 毫秒 | 不采用：快一倍，但错得多 |
| onnxruntime 动态 int8（矩阵乘 + 词表） | 21.8 MB | 1,897 | 2.4 毫秒 | 不采用 |
| 整个模型转 fp16 | 36.6 MB | — | — | 跑不了：CPU 上有个算子（ScatterElements 求和）不支持 fp16 |

## 无头整局对打（R1 种子前 100 个，单人 A10，纯 C#）

| 模型 | 通关 | 和 fp32 逐步完全相同的局 | 胜负和 fp32 不同的局 | 每个决策 |
|---|---|---|---|---|
| 原版 fp32（之前测的） | 63/100 | — | — | 9.7 毫秒（另一天测的，机器负载不同） |
| **权重 fp16** | **62/100** | 79/100 | 1 | 5.5 毫秒 |
| 词表 int8 + fp16 | 60/100 | 11/100 | 11 | 5.6 毫秒 |

权重 fp16 的版本 100 局里 79 局每一步都和原版一样，剩下的局是在几乎打平的地方换了个选择，最后只有 1 局胜负不同，63 和 62 在随机波动之内。速度看同一时间测的 PolicyCheck：4.4 和 4.5 毫秒，没有区别（加载时 ONNX Runtime 会把权重转回 fp32，所以内存占用和计算都和原版一样，省的只是安装包和硬盘）。

词表 int8 那版更小（28 MB），但 100 局里 89 局走法变了、11 局胜负变了，通关 60/100，看不出是不是真的变弱，为了 10 MB 不值得冒险。

## 怎么做

```powershell
.venv\Scripts\python.exe -I dev\compress_onnx.py
```

读 `out\onnx\ironclad.onnx`，写 `out\onnx\ironclad.fp16w.onnx`。`scripts\install_mod.ps1` 默认把它装成 mod 目录里的 `ironclad.onnx`（mod 代码不用改）；加 `-Fp32Model` 就装原版。

检查方法：

```powershell
.tools\dotnet\dotnet.exe dev\PolicyCheck\bin\Release\net9.0\PolicyCheck.dll out\golden\ironclad.bin out\onnx\ironclad.fp16w.onnx
```

```powershell
powershell -File dev\policy_run.ps1 -First 0 -Count 100 -NoBuild -Model out\onnx\ironclad.fp16w.onnx -Out out\policy\r1_100_fp16w.jsonl
```

（`policy_run.ps1` 新加了 `-Model` 参数，不写还是原版模型。）
