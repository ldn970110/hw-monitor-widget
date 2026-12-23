// 介面文字。要新增語言：在 Codes、Names、Fonts 各加一項，並在 Table 每一列補上翻譯。
using System;
using System.Collections.Generic;
using System.Globalization;

namespace HwMonitor
{
    static class Lang
    {
        public static readonly string[] Codes = { "zh-TW", "en", "ja", "ko" };
        public static readonly string[] Names = { "繁體中文", "English", "日本語", "한국어" };
        static readonly string[] Fonts = { "Microsoft JhengHei UI", "Segoe UI", "Yu Gothic UI, Meiryo UI", "Malgun Gothic" };

        static readonly Dictionary<string, string[]> Table = new Dictionary<string, string[]>
        {
            // 面板（空間有限，請盡量簡短）
            { "loading",      new[] { "讀取中…", "Loading…", "読み込み中…", "읽는 중…" } },
            { "paused",       new[] { "省電略過", "Paused", "省電中", "절전 중" } },
            { "needAdmin",    new[] { "需管理員", "Need admin", "要管理者", "관리자 필요" } },
            { "offline",      new[] { "未連線", "Not connected", "未接続", "연결 안 됨" } },
            { "split",        new[] { "部分流量", "split", "一部のみ", "일부만" } },
            { "noBattery",    new[] { "無電池", "No battery", "なし", "없음" } },
            { "total",        new[] { "合計", "Total", "合計", "합계" } },
            { "pluggedIn",    new[] { "已接電源", "Plugged in", "電源接続", "전원 연결됨" } },
            { "fullIn",       new[] { "充滿約", "Full in", "満充電まで", "완충까지" } },
            { "about",        new[] { "約", "About", "約", "약" } },
            // 選單
            { "title",        new[] { "硬體監控", "Hardware Monitor", "ハードウェアモニター", "하드웨어 모니터" } },
            { "topmost",      new[] { "永遠在最上層", "Always on top", "常に手前に表示", "항상 위에 표시" } },
            { "models",       new[] { "顯示硬體型號", "Show hardware models", "ハードウェア名を表示", "하드웨어 모델 표시" } },
            { "size",         new[] { "大小", "Size", "サイズ", "크기" } },
            { "autoStart",    new[] { "開機時自動啟動", "Start with Windows", "Windows 起動時に開始", "Windows 시작 시 실행" } },
            { "adminStart",   new[] { "開機時以系統管理員啟動", "Start with Windows as administrator", "Windows 起動時に管理者として開始", "Windows 시작 시 관리자 권한으로 실행" } },
            { "restartAdmin", new[] { "以系統管理員重新啟動（讀取風扇）", "Restart as administrator (fan speed)", "管理者として再起動（ファン回転数）", "관리자 권한으로 다시 시작 (팬 속도)" } },
            { "followSystem", new[] { "跟隨系統", "Follow system", "システムに合わせる", "시스템 설정 따르기" } },
            { "diagnostics",  new[] { "匯出診斷資訊", "Export diagnostics", "診断情報を書き出す", "진단 정보 내보내기" } },
            { "hide",         new[] { "隱藏到系統匣", "Hide to tray", "トレイに隠す", "트레이로 숨기기" } },
            { "showHide",     new[] { "顯示 / 隱藏", "Show / hide", "表示 / 非表示", "표시 / 숨기기" } },
            { "exit",         new[] { "結束", "Exit", "終了", "종료" } },
            { "startFailed",  new[] { "設定失敗，開機啟動沒有變更。", "Setup failed. The startup setting was not changed.", "設定に失敗しました。自動起動は変更されていません。", "설정에 실패했습니다. 시작 설정은 변경되지 않았습니다." } },
        };

        static int current = Detect();

        /// <summary>目前語言用來顯示中日韓文字的字型。</summary>
        public static string Font { get { return Fonts[current]; } }

        public static string T(string key) { return Table[key][current]; }

        /// <summary>空字串或不認得的代碼代表跟隨系統。</summary>
        public static void Use(string code)
        {
            int i = Array.IndexOf(Codes, code);
            current = i >= 0 ? i : Detect();
        }

        static int Detect()
        {
            string name = CultureInfo.CurrentUICulture.Name;
            return name.StartsWith("zh") ? 0 : name.StartsWith("ja") ? 2 : name.StartsWith("ko") ? 3 : 1;
        }
    }
}
