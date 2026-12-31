# 授權與來源 / Licence and credits

非官方的同人作品，跟 Neuro-sama、Evil Neuro 的創作者 Vedal 沒有關係，也沒有得到他的背書。
Unofficial fan work, not affiliated with or endorsed by Vedal, the creator of Neuro-sama and Evil Neuro.

## 哪個部分用哪種授權 / Which part has which licence

| 部分 | 授權 | 可以商用嗎 |
|---|---|---|
| 本專案新增和改寫的程式碼（這裡的 [`source`](source) 資料夾，安裝包裡也有） | [GPL-3.0](LICENSE) | 可以，要依 GPL-3.0 公開原始碼 |
| 角色圖，和由它們改畫的補幀、跳舞、唱歌的圖 | [CC BY-NC-SA 4.0](licenses/art_CC-BY-NC-SA-4.0.txt) | **不可以** |
| 設定、對話、選單畫面裡的插圖（ChaosFerret） | [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/) | 圖本身可以，要標作者 |
| 設定、對話、選單畫面裡的其他插圖（由 Paccha 的角色圖改作） | [CC BY-NC-SA 4.0](licenses/art_CC-BY-NC-SA-4.0.txt) | **不可以** |
| 14 首歌（`songs` 資料夾的 mp3） | 版權屬於 Vedal AI 和各位創作者，不是開源的 | **不可以** |
| 引擎、聲音、模型、字體 | 各自的授權，見下面 | 看各自的授權 |

整包因為含有角色圖，**不可以拿來商用或販售**。

**English:** The code written or changed for this project is GPL-3.0; the complete source is in [`source`](source). The sprites, and the pictures derived from them, are CC BY-NC-SA 4.0 (no commercial use). The illustrations in the windows are by ChaosFerret (CC BY 3.0) or were made from the sprites (CC BY-NC-SA 4.0). Everything else keeps its own licence, listed below. The package as a whole must not be used commercially.

## 再發布或修改時請遵守 / If you pass it on or change it

參考 [NeurolingsCE-Qt](https://github.com/qingchenyouforcc/NeurolingsCE-Qt#许可证) 的附加條款：

- 保留原始的版權聲明、授權聲明和作者資訊。
- 不要冒充本專案、NeurolingsCE、Neurolings 或 Vedal 的官方版本，也不要讓人誤會有得到他們的背書。
- 改過的程式碼一樣用 GPL-3.0，改過的角色圖一樣用 CC BY-NC-SA 4.0。

## 致謝 / Credits

**角色圖 / Sprites**
- Neuron、Eviling、Weuron：[Paccha](https://linktr.ee/paccha_)（CC BY-NC-SA 4.0）
- Tuteling、Vedaling：[Moneka](https://linktr.ee/monikaphobia)（CC BY-NC-SA 4.0）
- Neuroling、Evil Neuroling：[APG](https://ko-fi.com/apg43)
- 本專案改畫的圖（`tw_*`、`dance_*`、`sing_*`、`ride_*`）是從上面的圖改的。Changed: in-between, dancing and singing pictures were derived from the sprites above.
- 動作設定：[promote.](https://z.ne1.co)、dalekcraft

**介面插圖 / Interface illustrations**
- ["Neuro and Evil"](https://www.deviantart.com/chaosferret/art/Neuro-and-Evil-1003510649)，ChaosFerret（[CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)）：設定的「字幕外觀」「講話」、側邊的直圖、Neuro 和 Evil 的頭像。裁切、縮放過 / cropped and resized
- 其他的插圖是從 Paccha 的角色圖改的，加上了背景（CC BY-NC-SA 4.0）/ made from the sprites by Paccha, with backgrounds added

**參考和使用的專案 / Projects this builds on**
- [NeurolingsCE-Qt](https://github.com/qingchenyouforcc/NeurolingsCE-Qt)，轻尘呦 qingchenyouforcc（GPL-3.0）
- [web-mascot](https://github.com/CommentOut64/web-mascot)，CommentOut64（GPL-3.0-or-later）：角色包的修正
- [Shijima-Qt](https://github.com/pixelomer/Shijima-Qt)、[libshijima](https://github.com/pixelomer/libshijima)，pixelomer（GPL-3.0）：上面兩個專案的上游
- [Shimeji-ee](https://kilkakon.com/shimeji)，Kilkakon 與其他貢獻者；原作 [Shimeji](http://www.group-finity.com/Shimeji/)，Yuki Yamada / Group Finity：本桌寵的引擎。用的是 [Shimeji-Desktop](https://github.com/DalekCraft2/Shimeji-Desktop)（DalekCraft2）2023-11-18 的版本

**聲音 / Voice**（合成聲音，不是真人錄音 / synthetic, not recordings of a person）
- 聲音模型：XiaoYuanAI（作者在模型頁面標示 MIT）。轉成了 ONNX 格式，聲音內容沒有改。Converted to ONNX.
- [NeoTTS](https://github.com/CommentOut64/neo-tts)，CommentOut64（Apache-2.0）；[GPT-SoVITS](https://github.com/RVC-Boss/GPT-SoVITS)，RVC-Boss（MIT）
- chinese-roberta-wwm-ext-large（Apache-2.0）、G2PW（Apache-2.0）、CMU Pronouncing Dictionary、NLTK Data、Python 3.11（PSF）

**歌曲 / Songs**
- 14 首 Neuro-sama 和 Evil Neuro 的原創曲，版權屬於 Vedal AI 和各位創作者，不包含在 GPL-3.0 裡。製作名單在安裝包的 `songs/歌曲名單 Songs credits.txt`。14 original songs, © Vedal AI and their creators, not covered by the GPL-3.0.

**其他 / Others**
- Qwen2.5（Apache-2.0）、Ollama（MIT）、llama.cpp（MIT）
- hqx-java（LGPL-3.0 或更新版本）、JNA（Apache-2.0 或 LGPL-2.1）、AbsoluteLayout（CDDL / GPLv2+CPE）、NimROD Look and Feel（LGPL-2.1）、OpenCC（Apache-2.0）、jieba（MIT）、Eclipse Temurin 8u514-b01（GPLv2 + Classpath Exception，沒有改過，[原始碼 / source](https://github.com/adoptium/temurin8-binaries/releases/tag/jdk8u514-b01)）
- 字體：First Coffee（Khurasan）、源泉圓體 GenSenRounded2 TW（ButTaiwan，SIL OFL 1.1）
- 可以另外安裝的：whisper.cpp 與 Whisper（MIT）、Qwen3-VL（Apache-2.0）

完整的授權文字在安裝包的 `LICENSES` 資料夾，主要的幾份也放在 [licenses](licenses)。

## 原作者想要移除或修改標示 / If you made something in here

請開 [Issue](https://github.com/Weiwei1129/NeuroPet/issues)，會盡快處理。Please open an issue and it will be taken care of.
