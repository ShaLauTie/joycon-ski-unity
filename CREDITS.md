# 模型來源

遊戲裡的樹、岩石、賽車和賽道設施來自下面兩套免費模型,都是 CC0(公眾領域)授權,可以自由使用與散布。

| 模型 | 作者 | 套件 | 授權 |
| --- | --- | --- | --- |
| 雪地松樹、樹、枯樹、岩石、灌木、樹樁、倒木 | Quaternius (quaternius.com) | Ultimate Nature Pack | CC0 1.0 |
| 鹿、公鹿、狐狸、狼、哈士奇、柴犬 | Quaternius (quaternius.com) | Ultimate Animated Animal Pack | CC0 1.0 |
| 房屋、旅店、磨坊、鐘樓、馬廄、水井、推車、木桶、乾草、長椅、木箱、營火 | Quaternius (quaternius.com) | Medieval Village Pack | CC0 1.0 |
| 露營帳篷、營火 | Quaternius (quaternius.com) | Survival Pack | CC0 1.0 |
| 雲 | Quaternius (quaternius.com) | Platformer Game Kit | CC0 1.0 |
| 看台、帳篷、旗塔、燈柱、護欄 | Kenney (www.kenney.nl) | Racing Kit 2.0 | CC0 1.0 |

模型經過簡化與轉檔,合併成一個檔案:網頁版是 `docs/models.bin`,Unity 版是 `Assets/SkiGame/Resources/ski_models.bytes`(內容相同)。
轉檔程式在 `tools/bake_models.py`。

賽車道上的電動車(初代跑車、轎車、休旅車、不鏽鋼皮卡)是 `tools/bake_models.py` 用程式產生的低多邊形車,參考真實車款的比例,沒有廠徽,不是官方模型。

其餘的東西(人物、雪道、金幣、炸彈、道具、跳台、遠山)都是程式畫的。原本程式畫的松樹、岩石和小木屋也還在,和下載的模型混著出現。
