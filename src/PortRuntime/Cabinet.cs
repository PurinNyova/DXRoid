// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using MAI2.Util;
using Manager;
using Process;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace PortRuntime
{
    // The game still owns the entire portrait monitor. Landscape crops the same orthographic
    // camera to the bottom square and draws the sub-monitor data in a separate overlay canvas.
    public static class Cabinet
    {
        private static readonly List<ProcessBase> Screens = new List<ProcessBase>();
        private static readonly FieldInfo Container = typeof(ProcessBase).GetField("container", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ResultView = typeof(ResultProcess).GetField("_resultScoreViewType", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly List<Graphic> Parts = new List<Graphic>();
        private static UnityWebRequest request;
        private static Texture2D atlas;
        private static Font font;
        private static Canvas canvas;
        private static RectTransform root;
        private static int used, width, height;
        private static bool failed, dirty;
        private static float updateAt;
        private static Func<bool> refresh;
        internal static bool ScannerVisible { get; private set; }
        private static string screen;
        private static int jacketId;
        private static Texture2D jacket;
        private const int Left = -1040, Right = 1040;
        private static readonly Color Ink = new Color32(18, 52, 150, 255);
        private static readonly Color Pink = new Color32(220, 22, 124, 255);

        public static void OnStart(object process)
        {
            if (!PortConfig.Current.StopgapLayout || !(process is ProcessBase p)) return;
            switch (p.GetType().Name)
            {
                case "CommonProcess": case "FadeProcess": case "BlackoutFadeProcess":
                case "GenericProcess": case "ViewCommonWindowProcess": case "SwitchProcess":
                case "PleaseWaitProcess": return;
            }
            Screens.Add(p);
            Changed();
        }

        public static void OnRelease(object process)
        {
            if (process is ProcessBase p && Screens.Remove(p)) Changed();
        }

        private static void Changed()
        {
            screen = Screens.Count == 0 ? null : Screens[Screens.Count - 1].GetType().Name;
            jacket = null;
            refresh = null;
            dirty = true;
        }

        internal static bool Visible => !failed && atlas != null && screen != null && screen != "PowerOnProcess"
            && screen != "StartupProcess" && screen != "WarningProcess" && screen != "TestModeProcess" && screen != "ErrorProcess";

        internal static void Frame()
        {
            if (failed) return;
            try
            {
                if (atlas == null)
                {
                    if (request == null)
                    {
                        request = UnityWebRequestTexture.GetTexture(Application.streamingAssetsPath + "/cabinet/frame.png", true);
                        request.SendWebRequest();
                        return;
                    }
                    if (!request.isDone) return;
                    using (request)
                    {
                        if (!string.IsNullOrEmpty(request.error)) throw new InvalidOperationException(request.error);
                        atlas = DownloadHandlerTexture.GetContent(request);
                    }
                    atlas.wrapMode = TextureWrapMode.Clamp;
                    atlas.hideFlags = HideFlags.DontUnloadUnusedAsset;
                }
                if (!Visible)
                {
                    if (canvas != null) canvas.enabled = false;
                    return;
                }
                if (canvas == null)
                {
                    var host = new GameObject("DXRoid Cabinet", typeof(RectTransform), typeof(Canvas));
                    canvas = host.GetComponent<Canvas>();
                    canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                    canvas.sortingOrder = 32000;
                    root = new GameObject("Frame", typeof(RectTransform)).GetComponent<RectTransform>();
                    root.SetParent(host.transform, false);
                    font = Font.CreateDynamicFontFromOSFont(new[] { "Roboto", "Noto Sans CJK JP", "Droid Sans Fallback" }, 40);
                    if (font == null) font = Resources.GetBuiltinResource<Font>("Arial.ttf");
                    Parts.Clear();
                    dirty = true;
                }
                if (!canvas.enabled) canvas.enabled = true;
                bool playing = screen == "GameProcess";
                bool same = !dirty && width == Screen.width && height == Screen.height;
                if (same && (width <= height || Time.unscaledTime < updateAt)) return;
                updateAt = Time.unscaledTime + (playing ? .066f : .33f);
                if (same && refresh != null && refresh()) return;
                refresh = null;
                width = Screen.width;
                height = Screen.height;
                if (width < 1 || height < 1) return;
                var layout = new CabinetLayout(width, height, true);
                root.localScale = new Vector3(layout.Scale, layout.Scale, 1);
                dirty = false;
                ScannerVisible = !layout.Wide;
                used = 0;
                // Extend the bezel beyond the reference tablet on taller phones and wider displays.
                float x = width / layout.Scale / 2, y = height / layout.Scale / 2;
                float a = layout.Wide ? 1280 : 800, b = layout.Wide ? 800 : 1280;
                for (int side = -1; side <= 1; side += 2)
                {
                    if (x > a) Solid(side * (x + a) / 2, 800, x - a + 2, y * 2, Ink);
                    if (y > b) Solid(0, 800 + side * (y + b) / 2, x * 2, y - b + 2, Ink);
                }
                if (layout.Wide)
                {
                    var frame = Art(0, 800, 2560, 1600, 0, 0, 1280, 800);
                    frame.color = playing ? new Color(.68f, .68f, .82f) : Color.white;
                    Draw(playing);
                }
                else
                {
                    Art(0, 800, 1600, 2560, 1280, 0, 768, 1229);
                    Art(0,384,352,336,0,1616,440,420);
                }
                for (int i = used; i < Parts.Count; i++) Parts[i].gameObject.SetActive(false);
            }
            catch (Exception ex)
            {
                failed = true;
                if (canvas != null) canvas.enabled = false;
                Debug.LogError("[Cabinet] Restoring full monitor: " + ex);
            }
        }

        // Reuse a stable set of graphics. Positions use the mockup's 1600-high landscape grid.
        private static T Part<T>(float x, float y, float w, float h) where T : Graphic
        {
            if (used == Parts.Count || !(Parts[used] is T))
            {
                var go = new GameObject(typeof(T).Name, typeof(RectTransform), typeof(T));
                var graphic = go.GetComponent<T>();
                graphic.raycastTarget = false;
                graphic.rectTransform.SetParent(root, false);
                graphic.rectTransform.SetSiblingIndex(used);
                if (used < Parts.Count)
                {
                    UnityEngine.Object.Destroy(Parts[used].gameObject);
                    Parts[used] = graphic;
                }
                else Parts.Add(graphic);
            }
            var item = (T)Parts[used++];
            if (!item.gameObject.activeSelf) item.gameObject.SetActive(true);
            item.rectTransform.anchoredPosition = new Vector2(x, 800 - y);
            item.rectTransform.sizeDelta = new Vector2(w, h);
            return item;
        }

        private static RawImage Image(float x, float y, float w, float h, Texture texture, Rect uv)
        {
            var g = Part<RawImage>(x,y,w,h);
            g.texture = texture;
            g.uvRect = uv;
            if (texture != atlas || w != 2560) g.color = Color.white;
            return g;
        }

        private static void Solid(float x, float y, float w, float h, Color color)
        {
            Image(x,y,w,h,Texture2D.whiteTexture,new Rect(0,0,1,1)).color = color;
        }

        private static RawImage Art(float x, float y, float w, float h, int u, int v, int sw, int sh)
        {
            return Image(x,y,w,h,atlas,new Rect((u+.5f)/2048, 1-(v+sh-.5f)/2048, (sw-1)/2048f, (sh-1)/2048f));
        }

        private static void Picture(Texture t, int x, int y, int w, int h)
        {
            if (t != null) Image(x,y,w,h,t,new Rect(0,0,1,1));
        }

        private static Text Label(int x, int y, string value, int size, int w = 376, Color? color = null)
        {
            var t = Part<Text>(x,y,w,size * 1.45f);
            t.font = font;
            t.supportRichText = false;
            t.alignment = TextAnchor.MiddleCenter;
            t.fontStyle = FontStyle.Bold;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = Math.Min(16, size);
            t.resizeTextMaxSize = size;
            t.fontSize = size;
            t.color = color ?? Ink;
            t.text = value ?? "";
            return t;
        }

        private static void Panel(int x, string title)
        {
            Art(x,810,446,800,0,808,446,800);
            Header(x,435,title);
        }

        private static void Header(int x, int y, string title)
        {
            Art(x,y,404,82,454,x < 0 ? 808 : 898,404,82);
            Label(x,y,title,34,278,Color.white);
        }

        private static Text Pair(int y, string title, string value)
        {
            Label(Right,y-51,title,32);
            return Label(Right,y+23,value,62,386,Pink);
        }

        private static void Track()
        {
            if (GameManager.IsFreedomMode) Header(Left,1256,"FREEDOM");
            else if (GameManager.MusicTrackNumber > 0)
                Header(Left,1256,"TRACK  "+GameManager.MusicTrackNumber+" OF "+GameManager.GetMaxTrackCount());
        }

        private static string Percent(decimal score) => (decimal.Truncate(score * 10000) / 10000).ToString("F4", CultureInfo.InvariantCulture) + "%";

        private static void Draw(bool playing)
        {
            var user = Singleton<UserDataManager>.Instance.GetUserData(0);
            if (user == null || !user.IsEntry || screen == "AdvertiseProcess" || screen == "AdvDemoProcess")
            {
                ScannerVisible = true;
                Art(Left,800,440,420,0,1616,440,420);
                if (screen == "AdvertiseProcess" || screen == "AdvDemoProcess") refresh = () => true;
                var op = Singleton<OperationManager>.Instance;
                if (screen == "EntryProcess" && op != null && (op.IsClosed() || op.IsAimeOffline() || op.IsLoginDisable()))
                {
                    Panel(Right,"NOTICE");
                    Pair(742,"STATUS",op.IsClosed() ? "CLOSED" : op.IsAimeOffline() ? "OFFLINE" : "LOGIN PAUSED");
                    Pair(955,"PROFILE LOGIN","Unavailable");
                }
                else Art(Right,800,444,298,454,990,444,298);
                return;
            }
            var data = Container?.GetValue(Screens[Screens.Count - 1]) as ProcessDataContainer;
            var assets = data?.assetManager;
            var game = Singleton<GamePlayManager>.Instance;
            var score = GameManager.MusicTrackNumber > 0 ? game.GetGameScore(0) : null;
            if (score != null && score.IsEnable && playing)
            {
                Play(assets, game, score);
                return;
            }
            if (screen == "ResultProcess" && score != null && score.IsEnable)
            {
                var rivals = user.SelectMusicRivalScoreDataList;
                var views = ResultView?.GetValue(Screens[Screens.Count - 1]) as ResultProcess.ResultScoreViewType[];
                if (views != null && views.Length != 0 && views[0] == ResultProcess.ResultScoreViewType.RivalScore && rivals != null)
                {
                    int row = 0;
                    foreach (var rival in rivals)
                    {
                        if (rival.isDummy || rival.isMyScore || !rival.isView) continue;
                        if (row == 0)
                        {
                            Panel(Left,"PLAYER  01");
                            Label(Left,712,user.Detail.UserName,60);
                            Label(Left,872,Percent(score.GetAchivement()),68);
                            Panel(Right,"RIVALS");
                        }
                        Pair(610+row*126,rival.UserName,Percent(rival.Achievement/10000m));
                        if (++row == 5) break;
                    }
                    if (row > 0) return;
                }
                Results(score);
                return;
            }
            var detail = user.Detail;
            Panel(Left,"PLAYER  01");
            Track();
            var plateTexture = assets?.GetPlateTexture2D(detail.ViewPlateID);
            var profileIcon = assets?.GetIconTexture2D(0,detail.ViewIconID);
            Picture(plateTexture,Left,572,386,60);
            Picture(profileIcon,Left,776,266,266);
            Label(Left,977,detail.UserName,68);
            var rate = user.Option.DispRate;
            if (rate == DB.OptionDisprateID.AllDisp || rate == DB.OptionDisprateID.DispRate || rate == DB.OptionDisprateID.DispRateClass || rate == DB.OptionDisprateID.DispRateDan)
            {
                int plate = int.Parse(ResultProcess.GetRatePlate(detail.Rating),CultureInfo.InvariantCulture) - 1;
                Art(Left,1095,390,76,1368+plate%2*328,1240+plate/2*72,320,63);
                Label(Left+65,1095,detail.Rating.ToString(),44,150,Color.yellow);
            }
            switch (screen)
            {
                case "MusicSelectProcess": case "MusicSelectInfoProcess": case "SimpleSettingProcess":
                case "MapProcess": case "MapResultProcess": case "GetPresentProcess": case "CircleRewardProcess":
                case "CollectionGetProcess": case "GetMusicProcess": case "UnlockMusicProcess":
                    Header(Right,306,"PARTY");
                    bool ready = profileIcon != null && plateTexture != null;
                    for (int i=0; i<Math.Min(5,detail.CharaSlot.Length); i++)
                    {
                        int id = detail.CharaSlot[i], y = 451+i*182;
                        Art(Right,y,410,174,454,i==0 ? 1380 : 1562,410,174);
                        Label(Right+78,y-30,i==0 ? "LEADER" : "SLOT  0"+(i+1),27,192);
                        bool found = false;
                        foreach (var ch in user.CharaList)
                        {
                            if (ch.ID != id) continue;
                            var icon = assets?.GetCharacterTexture2D(id);
                            found = icon != null;
                            Picture(icon,Right-112,y,146,146);
                            Label(Right+78,y+28,"Lv. "+ch.DisplayLevel,48,205);
                            break;
                        }
                        if (id > 0 && !found) ready = false;
                    }
                    if (ready && (screen == "MusicSelectProcess" || screen == "MusicSelectInfoProcess" || screen == "SimpleSettingProcess"))
                    {
                        var slots = (int[])detail.CharaSlot.Clone();
                        var track = GameManager.MusicTrackNumber;
                        var iconId = detail.ViewIconID;
                        var plateId = detail.ViewPlateID;
                        refresh = () => {
                            if (iconId != detail.ViewIconID || plateId != detail.ViewPlateID || rate != user.Option.DispRate) return false;
                            if (track != GameManager.MusicTrackNumber || slots.Length != detail.CharaSlot.Length) return false;
                            for (int i=0; i<slots.Length; i++) if (slots[i] != detail.CharaSlot[i]) return false;
                            return true;
                        };
                    }
                    break;
                case "TrackStartProcess": case "MovieTrackStartProcess":
                    Panel(Right,"PERSONAL BEST");
                    int diff = GameManager.SelectDifficultyID[0];
                    if (diff >= 0 && diff < user.ScoreDic.Length && user.ScoreDic[diff] != null && user.ScoreDic[diff].TryGetValue(GameManager.SelectMusicID[0],out var best))
                    {
                        Pair(713,"ACHIEVEMENT",Percent(best.achivement/10000m));
                        Pair(951,"DX SCORE",best.deluxscore.ToString());
                    }
                    else Pair(810,"FIRST PLAY","—");
                    break;
                case "CourseResultProcess": case "GameOverProcess": case "DataSaveProcess": case "ContinueProcess":
                    Panel(Right,"TRACK RECORD");
                    int count = game.GetScoreListCount();
                    for(int i=Math.Max(0,count-5), row=0; i<count; i++,row++)
                    {
                        var past = game.GetGameScore(0,i);
                        if (past == null || !past.IsEnable) continue;
                        Pair(610+row*126,Singleton<DataManager>.Instance.GetMusic(past.SessionInfo.musicId)?.name.str,Percent(past.GetAchivement()));
                    }
                    break;
                case "RetryWaitProcess":
                    Panel(Right,"RETRY");
                    if (score != null)
                    {
                        Pair(635,"ACHIEVEMENT",Percent(score.GetAchivement()));
                        Pair(839,"MAX COMBO",score.MaxCombo.ToString());
                        if (score.IsCourse || score.IsChallenge) Pair(1043,"LIFE",score.Life+" / "+score.StartLife);
                    }
                    break;
                case "FestaPlayResultProcess": case "FestaFinalResultProcess":
                    Panel(Right,"FESTA");
                    var festa = user.userFestaData;
                    if (festa != null)
                    {
                        Pair(640,"SIDE",festa.festaSideId.ToString());
                        Pair(844,"POINTS",festa.currentTotalFestaPoint.ToString());
                        Pair(1048,"RANK",festa.circleRankInFestaSide.ToString());
                    }
                    break;
                case "CollectionProcess":
                    Panel(Right,"PROFILE");
                    Pair(674,"TITLE",Singleton<DataManager>.Instance.GetTitle(detail.ViewTitleID)?.name.str);
                    Pair(940,"PLAY COUNT",detail.PlayCount.ToString());
                    break;
                default:
                    Art(Right,800,444,298,454,990,444,298);
                    if (profileIcon != null && plateTexture != null)
                    {
                        var trackNumber = GameManager.MusicTrackNumber;
                        var iconId = detail.ViewIconID;
                        var plateId = detail.ViewPlateID;
                        var rating = detail.Rating;
                        refresh = () => user.IsEntry && iconId == detail.ViewIconID && plateId == detail.ViewPlateID &&
                            rating == detail.Rating && rate == user.Option.DispRate && trackNumber == GameManager.MusicTrackNumber;
                    }
                    break;
            }
        }

        private static void Play(AssetManager assets, GamePlayManager game, GameScoreList score)
        {
            var session = score.SessionInfo;
            var music = Singleton<DataManager>.Instance.GetMusic(session.musicId);
            Panel(Left,"NOW PLAYING");
            Track();
            if (jacket == null || jacketId != session.musicId)
            {
                jacketId = session.musicId;
                jacket = assets?.GetJacketTexture2D(jacketId);
            }
            Picture(jacket,Left,684,316,316);
            Label(Left,924,music?.name.str,54);
            Label(Left,1012,GameManager.IsUtage ? "UTAGE" : session.musicId < 10000 ? "STANDARD" : "DX",32);
            var notes = session.notesData;
            if (notes != null)
            {
                string level = GameManager.IsUtage ? "???" : ((MusicLevelID)notes.musicLevelID).GetName();
                Label(Left,1100,((MusicDifficultyID)session.difficulty).ToString().ToUpperInvariant()+"  "+level,44,376,Pink);
            }
            Panel(Right,"ACHIEVEMENT");
            var achievement = Label(Right,632,"",80,396);
            var possible = Pair(863,"MAX POSSIBLE","");
            Action extra = null;
            if (score.IsChallenge || score.IsCourse)
            {
                var life = Pair(1078,"LIFE","");
                extra = () => life.text = score.Life+" / "+score.StartLife;
            }
            else if (GameManager.IsFreedomMode)
            {
                var time = Pair(1078,"TIME LEFT","");
                extra = () => time.text = TimeSpan.FromMilliseconds(Math.Max(0,GameManager.GetFreedomModeMSec())).ToString(@"mm\:ss");
            }
            else if (game.IsGhostFlag())
            {
                var rank = Label(Right,1027,"",32);
                var vs = Label(Right,1101,"",62,386,Pink);
                extra = () => { rank.text = "VS  /  RANK "+game.GetVsRank(0); vs.text = Percent(game.GetVsAchieve(0)); };
            }
            else if (game.GetPlayerNum()>1 || session.isUtageCoop)
            {
                var sync = Pair(1078,"SYNC","");
                extra = () => sync.text = game.GetMaxChainCount(0).ToString();
            }
            decimal last = -1, max = -1;
            refresh = () => {
                var current = score.GetAchivement();
                var theory = score.GetDecTheoryAchivement();
                if (current != last) achievement.text = Percent(last = current);
                if (theory != max) possible.text = Percent(max = theory);
                extra?.Invoke();
                return jacket != null && ReferenceEquals(score,game.GetGameScore(0)) && jacketId == score.SessionInfo.musicId;
            };
            refresh();
        }

        private static readonly NoteScore.EScoreType[] Rows = { NoteScore.EScoreType.Tap, NoteScore.EScoreType.Hold,
            NoteScore.EScoreType.Slide, NoteScore.EScoreType.Touch, NoteScore.EScoreType.Break };

        private static void Results(GameScoreList score)
        {
            Panel(Left,"TIMING");
            Label(Left-90,603,"FAST",41,160); Label(Left+83,603,score.Fast.ToString(),72,178);
            Label(Left-90,747,"LATE",41,160,Pink); Label(Left+83,747,score.Late.ToString(),72,178,Pink);
            Label(Left-90,891,"MISS",41,160); Label(Left+83,891,score.MissNum.ToString(),72,178);
            Label(Left,1020,"MAX COMBO",32);
            Label(Left,1104,score.MaxCombo+" / "+score.TheoryCombo,55);
            Panel(Right,"JUDGMENTS");
            Art(Right,750,454,486,904,1240,454,486);
            for (int row=0; row<Rows.Length; row++)
                for (int col=0; col<5; col++)
                {
                    var judge = NoteJudge.JudgeBox.Critical - col;
                    uint n = row==4 ? score.GetJudgeBreakNum(judge) : score.GetJudgeNum(Rows[row],judge);
                    Label(Right-109+73*col,666+71*row,n.ToString(),34,66);
                }
            Pair(1102,"DX SCORE",score.GetDeluxeScoreAll()+" / "+score.TheoryDxScore);
        }
    }
}
