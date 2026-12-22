# 美食摄影与去网格 · food-photo-realism

一个用于制作写实菜品推广图的 Codex Skill，附带可在 Windows 上独立运行的网格纹检测和处理工具。

放大照片后，如果每片鸡蛋都卷成同样的形状，可以用实拍参考调整食材和火候。如果鸡蛋、盘沿、桌面都出现相同间距的细纹，可以先检测周期信号，再决定是否做定向滤波。这个技能把两种情况分开处理，尽量保留原图中的自然纹理。

## 安装

在 Windows PowerShell 中运行以下命令。需要先安装 Git。

```powershell
$codexRoot = if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $HOME '.codex' }
$skillDir = Join-Path $codexRoot 'skills\food-photo-realism'
git clone https://github.com/xiegefan/food-photo-realism.git $skillDir
```

也可以[下载 ZIP](https://github.com/xiegefan/food-photo-realism/archive/refs/heads/main.zip)，解压后将包含 `SKILL.md` 的目录命名为 `food-photo-realism`，放入 Codex 的 `skills` 目录。

## 在 Codex 中使用

生成菜品图时，需要当前环境提供图像生成能力。可以在新对话中使用以下示例。

**制作推广图**

> 用 $food-photo-realism 参考家常做法，生成一张白盘番茄炒蛋的菜单照。保留鸡蛋的薄边和番茄的籽瓤，检查网格纹，必要时用本地脚本去纹，附上两倍放大的局部。

**检查已有图片**

> 用 $food-photo-realism 检查这张原图。只分析我圈出的积木感可能来自哪里，先不改图。

**只处理网格纹**

> 用 $food-photo-realism 的本地去网格脚本处理这张照片，保留原图、构图和尺寸，给我看处理前后同一位置的细节。

## 独立运行检测工具

在仓库根目录使用 Windows PowerShell 5.1 或 Windows 上的 PowerShell 7。将示例里的 `dish.png` 换成自己的文件路径。检测与滤波在本地完成，无需调用图像生成模型。

```powershell
$tool = '.\scripts\PhotoGrid.ps1'
$check = & $tool -InputPath '.\dish.png' | ConvertFrom-Json
$check
```

若返回 `detected`，先查看原图，排除桌布、烤痕等真实纹理。确定需要处理后，另存一份 PNG 并生成 200% 局部预览。

```powershell
$result = & $tool -InputPath '.\dish.png' -OutputPath '.\dish-clean.png' -DetailPath '.\detail-200.png' | ConvertFrom-Json
$result
```

| 返回状态 | 含义 |
| --- | --- |
| `detected` | 发现有规律的双向或对角信号，尚未滤波 |
| `exported` | 已生成处理图，原文件保留 |
| `no_confident_grid` | 缺少足够的周期信号，跳过处理 |
| `ambiguous_jpeg` | 检测频率与 JPEG 分块频率重合，跳过处理 |
| `no_improvement` | 目标信号没有减弱，跳过保存处理图 |

默认测量全图，预览截取中央最多 600 × 500 像素。可用 `-Region '100,100,320,240'` 选择测量和预览区域，四项分别为左上角横坐标、纵坐标、宽、高，坐标从零开始。**滤波始终作用于整张图片。**

## 适用范围

- 输入为 8 位不透明 RGB PNG、全不透明 RGBA PNG 或 RGB JPEG，每边 256 至 4096 像素。脚本拒绝覆盖已有文件。导出的 PNG 不继承原图元数据。
- 检测重点是约 2 至 8 像素间距的周期纹。周期信号不能用来判定图片是否由 AI 生成。
- `change_percent` 表示同一位置、同一目标频率的亮度振幅降幅。评估视觉效果时，还应检查高光、食材边缘和背景是否自然。

完整工作流程见 [SKILL.md](SKILL.md)。
