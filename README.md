# Joy-Con 滑雪

**網頁版(用 Edge 或 Chrome 開):https://shalautie.github.io/joycon-ski-unity/**

網頁版的原始碼在 `docs/`,Unity 版在 `Assets/SkiGame`。

用 Switch 1 Joy-Con 的傾斜換道的滑雪遊戲:三條雪道,吃金幣、躲炸彈。地形、角色、特效全部由程式產生。

```

【安裝】
1. 開 Unity Hub,新增專案。範本選「Universal 3D」或「3D (Built-In Render Pipeline)」都可以,
   Unity 版本 2021.3 以上(含 Unity 6)。
2. 專案開好後,把這個壓縮檔裡的 Assets\SkiGame 整個資料夾,拖進 Unity 的 Project 視窗的 Assets 底下。
3. 按上方的 ▶ Play。不用擺場景,遊戲會自己建立雪山、角色和鏡頭。

【Joy-Con】
- 先在 Windows 藍牙配對好 Joy-Con,並關掉 Steam 和瀏覽器裡的 ski.html(同時只能有一個程式讀 Joy-Con)。
- 第一次會校正兩步,各倒數 5 秒:1/2 保持回正不動,2/2 往右傾斜後停住。
  不管 Joy-Con 怎麼固定都可以,傾斜 6 度以上就算過關,不用傾到最大。
- 校正會存起來,之後直接沿用。
- Joy-Con 一開始放歪了:按左下角「回正歸零」(或鍵盤 Z),保持你要的回正姿勢 5 秒,就會把現在的姿勢當成回正。
- 整個重來:按「完整重新校正」(或鍵盤 C),重做兩步。
- 左下角滑桿調換道角度(2~20 度,預設 5 度,越左越靈敏)。
- 沒有 Joy-Con 也能玩:鍵盤 ← → 換道,R 重新開始。

【單板模式】
- 左下角按「單板 Snowboard」或鍵盤 M 切換;站姿按旁邊的按鈕或鍵盤 G(Regular 左腳在前 / Goofy 右腳在前)。
- 單板用前後傾換道:Regular 前傾(Toe side)往右、後傾(Heel side)往左;Goofy 相反。
- 單板的校正和雙板分開存,第一次進單板模式會校正一次(站直不動 → 往腳尖方向前傾)。

【玩法】
- 金幣 10 分;連續吃金幣會累積連擊,每 5 枚倍率 +1(最高 x5),3 秒沒吃到或撞到炸彈就歸零。
- 跳台(橘白條紋):滑上去會自動起跳,可以飛過炸彈、吃空中的金幣,落地再加分。單板在空中會轉一圈。
- 道具:寶石(50 分)、愛心(補一條命)、磁鐵(7 秒內自動吸金幣)、護盾(擋一次炸彈)。
- 每 240 公尺有一段陡坡,滑進去會自動加速;跳台落地後也會加速 2.5 秒。
- 飛越賽車道:每 480 公尺會遇到一條橫越雪道的賽車道(上面有電動車在跑:2008 年的初代跑車、大小轎車、休旅車、不鏽鋼皮卡),前面三條道連成一整排紅白跳台,不管在哪一道都會起跳飛過去,落地 +50 分 × 連擊倍率。
- 每滑 10 公尺 +1 分;每 320 公尺通過一個拱門算過一關,+100 分。

【聲音】
- 有背景音樂、刮雪聲、風聲、金幣(連擊越高音越高)、倒數、起跳、落地、道具、過關、結束音效,全部由程式合成。
- 左下角按鈕或鍵盤 N 可以關閉聲音。網頁版要先用滑鼠點一下畫面才會出聲(瀏覽器的規定)。

【模型】
- 樹、岩石、村莊房屋、動物、營地、雲、賽車、看台等用的是 Quaternius 和 Kenney 的免費 CC0 模型,來源見 CREDITS.md。
- Unity 版要連同 Assets\SkiGame\Resources 資料夾一起複製(裡面是模型檔),少了它會退回程式畫的簡單模型。

【檔案】
Assets\SkiGame\Scripts\SkiGame.cs   遊戲流程、角色、金幣炸彈、畫面文字
Assets\SkiGame\Scripts\World.cs     雪山地形、樹、岩石、小屋、旗門、遠山、天空
Assets\SkiGame\Scripts\Rig.cs       人物骨架(有關節的滑雪者、雪板、雪杖、單板)
Assets\SkiGame\Scripts\JoyCon.cs    Joy-Con 連線與傾斜角度計算
Assets\SkiGame\Scripts\Mats.cs      材質與貼圖
Assets\SkiGame\Scripts\MeshBuilder.cs 模型產生
Assets\SkiGame\Plugins\x86_64\hidapi.dll  讀取 Joy-Con 用的函式庫(libusb/hidapi 0.14.0,Windows 64 位元)
```

`hidapi.dll` 來自 [libusb/hidapi](https://github.com/libusb/hidapi) 0.14.0 的官方 Windows 版本。
