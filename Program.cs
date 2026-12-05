using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ProcessWatchdog;

internal static class Program
{
    private const uint LbAddstring = 0x0180;
    private const uint LbInsertstring = 0x0181;
    private const uint LbDeletestring = 0x0182;
    private const uint LbSetcursel = 0x0186;
    private const uint LbGetcursel = 0x0188;
    private const uint LbGetcount = 0x018B;

    private const int WmCreate = 0x0001;
    private const int WmCommand = 0x0111;
    private const int WmTimer = 0x0113;
    private const int WmDestroy = 0x0002;
    private const int WmClose = 0x0010;
    private const int WmGetMinMaxInfo = 0x0024;
    private const int WmApp = 0x8000 + 1;         // heartbeat kick, posted by the managed tick pump
    private const int WmCtlcolorstatic = 0x0138;
    private const int WmCtlcoloredit = 0x0133;
    private const int WmCtlcolorlistbox = 0x0134;
    private const int WmLbuttondown = 0x0201;   // popup: WM_LBUTTONDOWN
    private const int WmPaint = 0x000F;         // popup: GDI paint (icon + text)
    private const int WmEraseBkgnd = 0x0014;    // popup: WM_ERASEBKGND

    // DrawTextW flags (real GDI values). DT_LEFT left-justifies each line and left-aligns
    // the block; DT_BOTTOM preserves the vertical placement that rendered correctly.
    private const int DtLeft = 0x0001;
    private const int DtTop = 0x0002;
    private const int DtWordBreak = 0x0010;
    // DT_CALC_RECT: DrawTextW only computes lprc and draws nothing. Every
    // measurement call must carry this flag, otherwise it blits the text onto
    // whatever DC it was handed (the main window's during MeasureAboutSide).
    private const int DtCalcRect = 0x0400;
    private const int DtNoPrefix = 0x0800;
    // BkMode
    private const int BkTransparent = 1;
    private const int BkOpaque = 0;

    // About popup message codes (the popup owns its input: caret + drag selection).
    // Real Win32 message numbers. Note that mouse input packs its coordinates
    // INTO lParam (x in the low word, y in the high word, both signed): lParam
    // is NOT a pointer to a POINT structure, and dereferencing it as one reads
    // an unmapped address and kills the process.
    private const int WmMousemoveMsg = 0x0200;    // WM_MOUSEMOVE
    private const int WmLbuttonupMsg = 0x0202;    // WM_LBUTTONUP
    private const int WmKeydownMsg = 0x0100;      // WM_KEYDOWN, wParam = virtual key code
    private const int WmKeyupMsg = 0x0101;        // WM_KEYUP
    private const int WmSetfocusMsg = 0x0007;     // WM_SETFOCUS
    private const int WmKillfocusMsg = 0x0008;    // WM_KILLFOCUS
    private const int WmSetcursor = 0x0020;       // WM_SETCURSOR (I-beam over the text)

    // Virtual key codes the popup accepts (Win32 values).
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkBackspace = 0x08;
    private const int VkEscape = 0x1B;
    private const int VkHome = 0x24;
    private const int VkEnd = 0x23;
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkC = 0x43;                 // Ctrl+C: copy the selection
    private const int VkA = 0x41;                 // Ctrl+A: select all

    // Caret blink period + timer id. The timer is started on WM_SETFOCUS with a
    // NULL callback, so WM_TIMER arrives in this window's own wndproc and
    // wParam carries AboutCaretTimerId.
    private const int AboutCaretBlinkMs = 500;
    private const int AboutCaretTimerId = 2;

    // gdi32 BitBlt raster op. WM_PAINT blits the pre-rendered popup bitmap with
    // SRCCOPY instead of repainting icon + glyphs pixel by pixel, which is what
    // keeps the caret blink from flashing the whole box.
    private const uint SrcCopy = 0x00CC0020;

    // Clipboard formats used by the popup's Ctrl+C.
    private const uint CfUnicodeText = 13;
    private const uint GmemMoveable = 0x0002;

    // About popup window styles. Not window-less: WS_CAPTION + WS_SYSMENU give
    // the box a real title bar with the system close button (X), while the
    // client area stays the painted square. The window is deliberately not
    // resizable (no WS_THICKFRAME) and has no minimize/maximize boxes.
    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsCaption = 0x00C00000;     // WS_BORDER | WS_DLGFRAME
    private const int WsSysMenu = 0x00080000;     // draws the X; SC_CLOSE -> WM_CLOSE
    private const int WsExToolwindow = 0x00000080;
    private const int AboutWindowStyle = WsPopup | WsCaption | WsSysMenu;

    private const int IdInterval = 101;
    private const int IdExeList = 102;
    private const int IdLogList = 103;
    private const int IdHeartbeat = 104;
    private const int IdPortList = 105;
    private const int IdPortEdit = 106;
    private const int IdAdd = 201;
    private const int IdRemove = 202;
    private const int IdStart = 203;
    private const int IdStop = 204;
    private const int IdSetScript = 205;
    private const int IdClearScript = 206;
    private const int IdLogFile = 207;
    private const int IdAbout = 208;
    private const int IdAboutCopy = 209;       // About popup right-click menu: copy the selection
    private const int IdAboutSelectAll = 210;  // About popup right-click menu: select everything
    private const int IdAddPort = 211;      // GUI button: monitor the port typed into the "New port" box
    private const int IdRemovePort = 212;   // GUI button: drop the selected monitored port
    private const int IdSetPortScript = 213; // GUI button: pick the script a selected port triggers
    private const int IdTrayOpen = 301;    // tray menu: open the GUI window
    private const int IdTrayStart = 302;  // tray menu: start the watchdog
    private const int IdTrayStop = 303;   // tray menu: stop the watchdog
    private const int IdTrayLog = 304;    // tray menu: open log.txt
    private const int IdTrayExit = 305;   // tray menu: exit the application

    private const int IdTrayEnable = 401;  // GUI checkbox: enable the system-tray icon
    private const int IdTrayMinimize = 402; // GUI checkbox: minimize to tray when the window is closed

    private const int TrayIconId = 1;

    private const int WmTaskbarCreated = 0x0420;   // broadcast when Explorer restarts
    private const int WmTrayMessage = 0x8000 + 2;  // owner window message for tray icon clicks

    private const int Shell_NotifyIcon_NIF_MESSAGE = 0x00000001;
    private const int Shell_NotifyIcon_NIF_ICON = 0x00000002;
    private const int Shell_NotifyIcon_NIF_TIP = 0x00000004;
    private const int Shell_NotifyIcon_NIM_ADD = 0;
    private const int Shell_NotifyIcon_NIM_MODIFY = 1;
    private const int Shell_NotifyIcon_NIM_DELETE = 2;

    private const uint MfString = 0x0000;
    private const uint MfSeparator = 0x0800;
    private const uint MfEnabled = 0x0000;
    private const uint MfGrayed = 0x0001;

    // TrackPopupMenu flags. TPM_RETURNCMD makes the call return the clicked
    // command id directly instead of routing WM_COMMAND, and TPM_RIGHTBUTTON
    // accepts the same right button used to open the menu for item selection.
    // TPM_BOTTOMALIGN anchors the menu so the cursor sits at its top edge, the
    // familiar behavior for a tray context menu.
    private const uint TpmLeftalign = 0x0000;
    private const uint TpmRightbutton = 0x0002;
    private const uint TpmBottomalign = 0x0008;
    private const uint TpmReturncmd = 0x0100;

    private const uint WmLbuttonup = 0x0202;
    private const uint WmLbuttondblclk = 0x0203;
    private const uint WmRbuttonup = 0x0205;
    private const uint WmContextmenu = 0x007B;

    private const uint BmGetcheck = 0x00F0;
    private const uint BmSetcheck = 0x00F1;

    private const int TimerId = 1;
    private const int DefaultIntervalSeconds = 5;
    private const int DefaultHeartbeatMinutes = 60;
    private const int MaxHeartbeatMinutes = 1440;
    private const int HeartbeatSweepSeconds = 60;

    private const uint OfnExplorer = 0x00080000;
    private const uint OfnPathmustexist = 0x00000800;
    private const uint OfnFilemustexist = 0x00001000;
    private const uint OfnNochangedir = 0x00000008;
    private const uint OfnEnableSizing = 0x00800000;
    private const uint CoInitApartmentThreaded = 0x2;

    private const string WindowClass = "ProcessWatchdogWindow";

    // icon.ico (16px .. 256px) embedded at compile time so the single published
    // .exe carries its own taskbar icon without any extra files on disk.
    // 48x48 icon pixels (top-down RGBA, 9216 bytes) decoded from the PNG frame of
    // icon.ico at build time, so WM_PAINT can blit them with SetPixel without any
    // GDI icon handle (CreateIconFromResourceEx/DrawIconEx are broken for PNG ICOs).
    private const string IconPixelsBase64 = "+vPr//by6v/38+v/9/Hp//Xw6f+HsXz/UpRG/2egW//X38n///v7/6fDmv9NkUP/Yp5c//Du5P/B0rT/UpND/1uYTv9Zl0z/WphM/1uZTP9ZmEr/WZhK/1qYSv9bmEv/WphK/1mYS/9amEv/WphL/1qXS/9bmEv/XJlL/1yaTv9RkkX/v9G0/+jp3P9jnlz/U5VM/6nFnv//+/n/2+DP/2yiYv9VlUr/kLaF//bx6v/28ur/+PPr//by6v/79O7/5efY//rz6//28un/9fHp//rz7f/t7OL/eKls/0+SQv9wo2T/2uHP//v08P96qW//RY1A/5W6jP+qxJz/TpFB/1qYTf9ZmEr/V5dK/1aWSf9Wlkj/V5dJ/1eXSv9Yl0v/V5ZJ/1aWSf9Ylkn/WZdK/1mXSv9Yl0n/WZdK/1yZTv9RkkX/q8Sg/5a5i/9NkUT/g693//749P/b4tH/dahq/1WWSP+Er3X/7+3i//jz7P/28un/9vLq//v07P/j5db/gKx0//Pv5f/48+r/9vHn//Xx6f/89fD/6end/3OlZv9NkD//ZZ1X/7fOrf+5zq7/VJRL/1aXTf9lnlj/VpdL/1eXSv9YmEr/WZhL/1iYS/9Yl0z/VpdM/1eYTf9Xl0v/VpdK/1iYTP9ZmEz/WZhM/1mYTf9amEz/WJZK/1mXS/9YmE3/ZZ5c/1uYT/9amE3/v9Gz/7bOrv9moFv/U5RE/32rb//t7OD/+/Tt//bx5//28Ob/+fLr//Pv5f97qHH/VJFG/5y8kP//+ff/9fHo//Xx6f/28uv//Pbx/+np3P+ArXH/UpND/1OUSv9hnFf/W5hO/1eWSv9WlUn/VpZK/1eWSf9Wlkr/TZFA/0uRP/9MkUL/SpBB/0ySRP9Pk0f/UZRI/1CURv9OkkH/TpFB/02RQf9Rk0P/WZdL/1mYS/9Zl0v/WJZM/1yZTv9gnFL/Zp9b/1eXTP9Vlkb/hK92/+vs4P/79Oz/9e/k//bx6P/28ur///n0/5+9kv9TkEf/XpdP/1qVTP+zyqb//vby//z17//18en/9fLq//z18P/18en/l7mK/1WTSP9Xlkv/WZdN/1eVSv9Xlkv/VpVI/1eWSv9VlUr/kLeE/7DKp/+uyab/tMyq/8HUtv/L2cH/zdnC/8PUuP+2zKr/ssqm/7bNq/+TuIj/WJZK/1qYTP9Zl0r/W5hN/1qYTP9fmlD/XZpP/1qYSv+avIz/9fHo//r07P/18Ob/9fHn//z38f//9/P/scim/1iUTP9hmVH/XpdO/16YUP9Vk0b/gq50/9zjz///9/T/+PPr//Tx6f/38+z///f0/6/Hov9Uk0b/VpVM/1iWT/9Wlkr/WJdK/1mXS/9SlEf/1d7I///////99/L///jy///38P//9/H///fy///48///9/P//fXv///+/v/U3cf/VpVJ/1qXSv9bmEv/WphN/12aT/9Zl0v/WJdK/7LKpP/89fD/9/Lq//Tw5//38ur///n3/+Dl1P+Frnf/UpJF/16YT/9gl1D/XppP/1yYT/91pWf/bqFe/2CaUv+sxp7/+PPs//728v/08en/9fHo//728f/A0LP/X5hT/1OUS/9ZmE3/WZdJ/1qZS/9Ulkj/ZqBc/9jgy///+fb//Pfy//v07f/69Oz/+/Xv//v18P/89vD///n1/9Xeyf9lnlr/V5ZJ/1uYSv9al0v/XJlP/1SVSP9hnFP/xNW2//738v/08ej/8/Ho///39P/79vD/tcyp/2edVf9vol//cqRl/1yWTv9fmE//UIRC/3OnZf/u7OL/9vHp/7/Rs/9dmU//e6tr/9XfyP//+PT/+fTt//Lw5v//+PP/2uDO/2ugX/9Pk0b/WplO/1qYSv9cmk3/U5VJ/2OcV/+vyaL/0NzE/9/l0v/n6tv/5+rb/+Dm1f/R3sb/rsmi/2GbVP9VlEb/XJhM/1mXSv9amE3/UZRE/2yjXv/c4s7///jz//Px6P/69e////n2/9fgzP+BrnT/Y5xR/8XVt//38ur/7Ovg/3CiYv9SiEL/OVkv/2qkXP/p6d3///fy//728f/Y4Mz/dKdn/1SUR/+XvIz/6erd///49f/08un//fbv/+jp2/97q2//UJRG/1mYTv9bmEv/XppO/1iXTP9Qk0X/VpZJ/12aUP9inFb/Y51W/16aUv9VlUn/T5FB/1mWSv9cmUz/WZhK/1uZTf9Qk0L/eqpr/+jq2v/89e7/8/Dn///69//s7eD/m76P/1mXSv91pmT/3OPO///49f//+PP/6Ofa/2ahWP85Wi7/Jzkh/12ZTf+Aq3P/2N/K//z18P//9/T/8O7k/6LBlv9UlUr/Yp5Y/7bNqv/69O3/+vXu//n07P/x7uT/f61y/0+URv9ZmFD/WJZK/1aaSP9bmU7/WJhM/1eXSv9Vlkn/WJdJ/1qYTP9bmEz/XppO/1KaR/9Vlkn/XJlO/1GTQ/9/rHL/8e/j//nz6//58+z//vfy/8DStP9mn1v/V5ZK/6TCl//x7+b///r4//318P/b4c//gKx1/1qYS/8oOiH/GycX/1+VTf9Vk0f/V5dL/5u9jv/j5tf///fz///8+//d49L/fKxy/0eNPf99rHD/5OjX//728P/48+r/8vDl/4Gtcv9MlEH/f5No/4eRa/9SmET/WpdM/1iXSv9Yl0r/W5hM/12ZTv9emU3/UptH/4OSaf+Dkmn/TJRA/4Wvdv/08ef/+fPr//728P/o69z/h7N9/0mOP/99rXP/3uXT///9/f//+PT/4+fY/5q9kf9ZmFD/VJRI/1yWTf8bKBj/GygY/16VTP9amU3/ZZZW/1mTSf9jnFX/lLiH/87awf/78+3///j1/8PVuP9to2L/XZpR/77Ssv/+9vH//PXu/+3r4P96qmz/XJhN/8eKmP+WjXb/VphI/1yYTf9bmUz/W5lO/16ZT/9Wm0n/lpF1/9CInP9fllD/eKlr//Du4//69e3//fXw/8DTtP9fnFb/Z6Be/8LVt///+/j//vbz/9Tey/+Wu47/Yp1a/1aUTf9pllr/XJpQ/1yWTP8bKBj/Jzch/1ybTP9yk1z/5IGl/7OKif9Wl0v/VZZH/16fUP98sW7/k7qF/7nOrv/L2sL/l7qM/1qYTv+fwJT/8/Ho///+/v/V3Mf/S5ZB/5aRdf/mg6z/a5VZ/1ubTf9gm1L/YZxU/12dUP9qmFn/5oSp/6GRfP9OmEP/1dzG///+/v/08Of/nr+W/1eYT/+Vuoz/yNa+/7rOrv+YvYz/gbV1/2CiVv9XmE7/VZhN/7OKiP/mgqj/dJNf/1mbS/8nNyH/NU8t/16gTv9tklj/2Iqe/7GYiv9doFP/XpRS/016Q/9Bajn/b5lk/4a1e/+FtHn/hbB5/1mWTv9IjDz/fqxy/9Lex/+owpn/UphF/4OUaf/tg7D/nol6/0+TQ/9Uk0j/VZNJ/0+WRv+cjXr/74Ov/42Sbv9VmUj/pcCW/83cw/95qnD/RIk8/1yZUv+NtYD/irZ+/4i1fv9wmWb/Q2w6/016Q/9glFL/X6BS/7OXiv/aiqH/bJFZ/12eTf81Tiv/SnE//1+bUP9bm0z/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BwUE/wcDBP8VGhH/EhgP/wQAAv8AAQD/JBgb/9Z4nP/w3N7//P/6//r68v/06eb/5a2//96Srf/djar/35Cs/+eqvv/ux9D/787V/+WhuP/de57/34Ci/9t5nf/ifKL/vW2M/xMOEP8IBQX/IBQa/wUGBv+uaIb/6qnB/+Chtv/cgqT/2nue//HY3P/8//b/+vrx//n57v/37+n/9erm//fu6v/6+fL//Pvz//n17v/sytL/6JWx/6xngf8SDQ3/CAQF/z1bM/9emE//XphQ/zlYMf8DAgL/Dg4N/6hmgf/ok7L/68fP//r18P/8+/T/+vnx//fv6//26+f/9+/o//v68f/7+/L//f/3//HV2v/cd5z/3YKk/+Cit//tp8D/qGF9/wYGBv8lFxz/akBT/wAAAP+ahYz////6//b47//w1Nj/24Ci/92Hp//16Of/+fTt//jy7P/69vD/+vjx//v28f/7+PP/9+zq/+Kgtv/bfJ3/3YGi/047Rf8AAAD/OSQq/3ifZP9UmEr/VppM/3meZv83Iyr/AAEA/049R//cf6L/23md/+Kdtv/37ev/+/jx//v28f/7+PP/+/fx//r07//79vH/9uno/96Jqf/cg6X/79ba//b47/////z/lH+E/wAAAP9oPU3/r2WC/wMBAv9naGb///33//Xv6v/7/fX/8NPZ/+GZs//z4eL/+fbr//jy6v/59O7/+PLr//n18P/58+//4pqz/9p5m//niar/pmiA/xscHv8BAAD/i1dp/3mcY/9Ulkr/UpZJ/32cZ/+QV2z/AQAA/xwgI/+eZXz/6oeq/9p5nf/hmLH/+fLu//v28P/69O//+/bx//r18P/59+//8+Hh/+Get//v1dr//Pz0//bv6v///fj/Z2Zj/wUBAv+vZoL/3n+j/ysYIP8iIyT/8evm//nz7f/58/D/+vjw//r47v/69+//+fTt//r07v/59O3/+PHq//v88//ossL/3Hue/96FpP/ihKb/YkdU/wQHBv82HSf/0ISc/2SYU/9ZmUz/VpdL/2iXV//Ug53/Mhwn/wUKCv9dRVL/4oGj/96Eo//afJ7/5rLC//389f/69PD/+vTu//jz6//59O7/+vbv//n47f/59+//9/Hs//nz6//w6eP/JCIi/zEbIv/egqb/6ois/3lIW/8AAAD/rKim/////v/y7eb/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";
    private static byte[]? _iconPixels;
    private const string IcoBase64 =
      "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";

    private static readonly WndProc WindowProcDelegate = WindowProc;
    private static readonly nint WindowProcPtr = Marshal.GetFunctionPointerForDelegate(WindowProcDelegate);

    private static nint _hwnd;
    private static nint _intervalEdit;
    private static nint _heartbeatEdit;
    private static nint _exeList;
    private static nint _logList;
    private static nint _statusLabel;
    private static nint _addButton;
    private static nint _removeButton;
    private static nint _setScriptButton;
    private static nint _clearScriptButton;
    private static nint _startButton;
    private static nint _stopButton;
    private static nint _logFileCheck;
    private static nint _trayCheck;
    private static nint _trayMinimizeCheck;
    private static nint _portList;
    private static nint _portEdit;
    private static nint _addPortButton;
    private static nint _removePortButton;
    private static nint _setPortScriptButton;
    private static nint _hIconApp;
    private static nint _hIconTray;          // 16x16 render for the taskbar, destroyed in WmDestroy
    private static nint _hHookWnd;           // hidden owner window for the tray icon (never shown)
    private static readonly WndProc TrayHookProcedureDelegate = TrayHookProcedure;
    private static readonly nint TrayHookProcedurePtr = Marshal.GetFunctionPointerForDelegate(TrayHookProcedureDelegate);

    // About box (GDI-painted captioned popup, toggleable from the About button)
    private const string AboutWindowClass = "ProcessWatchdogAbout";
    private delegate nint AboutWindowProcDelegate(nint hwnd, uint msg, nuint wParam, nint lParam);
    private static readonly AboutWindowProcDelegate AboutWindowProcDelegateRef = AboutWindowProc;
    private static readonly nint AboutWindowProcPtr = Marshal.GetFunctionPointerForDelegate(AboutWindowProcDelegateRef);

    private static bool _aboutClassRegistered;
    private static nint _aboutInstance;      // hInstance written back by RegisterClassW
    private static nint _hAboutWnd;          // 0 while the popup is closed
    // The About popup text is inlined here (the abouttext.txt file is only a build-time
    // reference and is deleted from the shipped app, so nothing is read at runtime).
    private const string AboutText =
        "Regurgit8 is a retired geezer vibe-coding random applications in his limited spare time.\n\n" +
        "Enjoying this utility? If you find it useful, consider making a small donation to the Bitcoin Lightning Address below. " +
        "Every contribution is appreciated and helps support continued development of something, if not this software. Thank you for your support!\n\n" +
        "exquisitemelody4087@getalby.com";

    private static string _aboutText = AboutText;
    private static int _aboutSide = 280;     // side in px, measured at show time
    private static nint _hAboutIcon;         // 48px HICON, freed in the popup WmDestroy
    private static nint _hAboutFont;
    private static bool _aboutFontIsStock;
    // The embedded icon is a 48x48 RGBA buffer; it is blitted at 2x (96x96) and
    // centred vertically inside the popup square.
    private const int AboutIconSource = 48;
    private const int AboutIconSide = 96;
    private const int AboutIconLeft = 14;
    private const int AboutTextLeft = AboutIconLeft + AboutIconSide + 16;

    // Popup palette (BGR as GDI wants it). One background colour covers the whole
    // box: the class brush, the off-screen buffer and the text cells all use
    // AboutBkColor, so the painted square has no mismatched patches. The selection
    // colour is a saturated blue that stands clearly apart from the green theme,
    // so a highlighted range is unmistakable.
    private const uint AboutTextColor = 0x00B4D7A8u;
    private const uint AboutBkColor = 0x001E4D2Bu;
    private const uint AboutSelectionColor = 0x00996633u;   // RGB(0x33, 0x66, 0x99)

    // Text layout: _aboutText is word-wrapped into lines, and every character
    // keeps the exact x position DrawTextW lays it at, so the caret and the
    // selection highlight line up with the glyphs instead of guessing.
    private static readonly List<int> _aboutLineStart = [];   // first char index of each line
    private static readonly List<int> _aboutLineEnd = [];     // exclusive end char index
    private static readonly List<int> _aboutLineTop = [];     // 0-based top of each line
    private static readonly List<int> _aboutLineRight = [];   // right edge of each line
    private static int[] _aboutCharX = [];                    // x of each char, -1 when not drawn
    private static int _aboutLineHeight = 16;
    private static int _aboutTextTop = 14;                    // block offset inside the square
    private static int _aboutMaxRight;                        // right edge of the widest line

    // Caret + selection state (char indices into _aboutText)
    private static int _aboutCaret;
    private static int _aboutAnchor;
    private static bool _aboutCaretOn;
    private static bool _aboutShift;
    private static bool _aboutCtrl;
    private static bool _aboutDrag;

    // Double-buffered rendering. The icon and the text (with any selection
    // highlight) are composed into an off-screen bitmap; WM_PAINT only blits it.
    // The blinking caret is painted on top of the blit, never into the cache, so
    // a blink repaints a few pixels instead of erasing and redrawing the whole
    // box — the old full-window erase/repaint is what made the popup flash.
    private static nint _aboutCacheDc;      // memory DC holding the composed box
    private static nint _aboutCacheBmp;
    private static nint _aboutCacheBmpOld;  // bitmap the memory DC held before ours
    private static int _aboutCacheW;
    private static int _aboutCacheH;
    private static bool _aboutCacheDirty = true;
    private static nint _aboutIconDc;       // 96x96 pre-rendered icon, blitted into the cache
    private static nint _aboutIconBmp;
    private static nint _aboutIconBmpOld;

    private static nint _hbrWindowBg;
    private static nint _hbrControlBg;
    private static nint _hbrListBg;
    private static nint _hbrAboutBg;       // About popup background (its own class brush)
    private static nint _hbrAboutSel;      // About popup selection highlight

    private static bool _monitoring;
    private static bool _forceExit;         // set by the tray "Exit" item: close must really quit
    private static string _configPath = string.Empty;
    private static string _logPath = string.Empty;
    // Starts past-due so the first "still running" verification is logged immediately
    // at startup (WmCreate calls OnHeartbeatTick), and afterwards the configured
    // period is respected between heartbeats.
    private static DateTime _lastHeartbeat = DateTime.MinValue;
    private static System.Threading.Timer? _heartbeatTimer;
    private static readonly List<WatchEntry> _entries = [];

    private sealed class WatchEntry
    {
        public string ExePath { get; set; } = string.Empty;
        public string? LaunchScript { get; set; }
    }

    private static readonly List<PortEntry> _ports = [];

    // One monitored LAN port. Everything about the probe (socket handle, when the
    // non-blocking connect was issued) lives on the entry and is rewritten on
    // every monitoring cycle, so a port is always judged from a fresh socket and
    // a stale handle can never decide the current state.
    private sealed class PortEntry
    {
        public PortEntry(string ipText, uint address, int port)
        {
            IpText = ipText;
            Address = address;
            Port = port;
        }

        public string IpText { get; }
        public uint Address { get; }      // IPv4 as one number, 10.20.30.40 -> 0x0A141E28
        public int Port { get; }
        public string? TriggerScript { get; set; }

        // Last observed state, whether the closed -> open transition already
        // fired the trigger script (a later open -> closed transition rearms it),
        // and whether a probe has decided the port at all yet.
        public bool Open;
        public bool Fired;
        public bool Settled;

        // Pending probe: the socket whose non-blocking connect is still in
        // flight, and when it was issued. 0 / 0 means "no probe outstanding".
        public nint ProbeSocket;
        public ulong ProbeSince;
    }

    // One live instance of a watched executable as seen during a single
    // monitoring cycle. Instances are only ever built fresh: nothing about a
    // process (handle, PID, start time) is carried over into the next cycle.
    private sealed class RunningInstance
    {
        public RunningInstance(int pid, DateTime? startTime)
        {
            Pid = pid;
            StartTime = startTime;
        }

        public int Pid { get; }
        // null when the process exited (or denied access) before the start
        // time could be read; the instance still counts as running.
        public DateTime? StartTime { get; }
    }

    [STAThread]
    private static void Main()
    {
        _configPath = Path.Combine(AppContext.BaseDirectory, "watchdog.cfg");
        _logPath = Path.Combine(AppContext.BaseDirectory, "log.txt");
        CoInitializeEx(IntPtr.Zero, CoInitApartmentThreaded);

        _hbrWindowBg = CreateSolidBrush(0x002B4D1E);      // dark forest green
        _hbrControlBg = CreateSolidBrush(0x001B331E);     // deep green (edit)
        _hbrListBg = CreateSolidBrush(0x000D260D);        // very deep green (listboxes)
        _hbrAboutBg = CreateSolidBrush(AboutBkColor);    // About popup background
        _hbrAboutSel = CreateSolidBrush(AboutSelectionColor); // About selection highlight

        _hIconApp = LoadAppIcon();

        var wc = new WndClassW
        {
            lpfnWndProc = WindowProcPtr,
            hInstance = GetModuleHandle(null),
            hIcon = _hIconApp,
            lpszClassName = WindowClass,
            hCursor = LoadCursor(IntPtr.Zero, 32512),
            hbrBackground = _hbrWindowBg
        };
        RegisterClassW(ref wc);

        // May already hold the value published during WM_CREATE; re-assign so a
        // failed CreateWindowExW leaves _hwnd at zero instead of a dead handle.
        nint created = CreateWindowExW(
            0,
            WindowClass,
            "Regurgit8's Process Watchdog",
            0x00CF0000,
            // 720x560, not 720x520: the title bar plus the bottom border eat
            // roughly 40 px, so a 520 tall window leaves only the top 40% of the
            // status label at client y=472 visible. 560 shows "Monitoring",
            // "Paused" and friends in full without the user resizing.
            100, 100, 720, 560,
            IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);

        _hwnd = created;

        if (created == IntPtr.Zero)
            return;

        ShowWindow(_hwnd, 5);
        UpdateWindow(_hwnd);

        var msg = default(Msg);
        while (GetMessageW(out msg, IntPtr.Zero, 0, 0))
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }
    }

    private static nint WindowProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        switch (msg)
        {
            case WmCreate:
                // CreateWindowExW is still inside this handler, so Main's
                // `_hwnd = CreateWindowExW(...)` has not run yet. Publish the
                // handle immediately: monitoring auto-starts right here, and
                // SetTimer must be bound to the real window. SetTimer(NULL, ...)
                // creates a thread timer whose WM_TIMER arrives with hwnd = 0,
                // which DispatchMessageW silently drops — the watchdog would
                // then perform exactly one enumeration and never check again.
                _hwnd = hwnd;
                BuildUi(hwnd);
                LoadConfig();
                StartHeartbeatPump();
                if (IsTrayEnabled())
                    CreateTrayIcon();
                Log("Regurgit8's Process Watchdog started.");
                OnHeartbeatTick();  // first "still running" verification, logged right away
                AutoStartMonitoringIfConfigured();
                return 0;

            case WmCommand:
                HandleCommand((int)(wParam & 0xFFFF));
                return 0;

            case WmTimer:
                if (wParam == TimerId)
                    OnWatchTick();
                return 0;

            case WmApp:
                OnHeartbeatTick();
                return 0;

            case WmCtlcolorstatic:
            case WmCtlcoloredit:
            case WmCtlcolorlistbox:
                return HandleControlColor(msg, wParam);

            case WmGetMinMaxInfo:
                SetMinimumWindowSize(lParam, 640, 460);
                return 0;

            case WmClose:
                SaveConfig();
                if (!_forceExit && IsTrayEnabled() && IsMinimizeToTrayEnabled())
                {
                    // Keep running in the system tray without changing watchdog state.
                    // The About box is owned by this window, so take it down too.
                    if (_hAboutWnd != 0)
                        DestroyWindow(_hAboutWnd);
                    ShowWindow(hwnd, 0 /* SW_HIDE */);
                    return 0;
                }
                if (_monitoring)
                    StopMonitoring();
                DestroyWindow(hwnd);
                return 0;

            case WmDestroy:
                if (_heartbeatTimer != null) { _heartbeatTimer.Dispose(); _heartbeatTimer = null; }
                if (_hHookWnd != IntPtr.Zero)
                {
                    RemoveTrayIcon();
                    DestroyWindow(_hHookWnd);
                    _hHookWnd = IntPtr.Zero;
                }
                if (_hbrWindowBg != IntPtr.Zero) DeleteObject(_hbrWindowBg);
                if (_hbrControlBg != IntPtr.Zero) DeleteObject(_hbrControlBg);
                if (_hbrListBg != IntPtr.Zero) DeleteObject(_hbrListBg);
                if (_hbrAboutBg != IntPtr.Zero) DeleteObject(_hbrAboutBg);
                if (_hbrAboutSel != IntPtr.Zero) DeleteObject(_hbrAboutSel);
                if (_hIconApp != IntPtr.Zero) DestroyIcon(_hIconApp);
                if (_hIconTray != IntPtr.Zero && _hIconTray != _hIconApp) DestroyIcon(_hIconTray);
                PostQuitMessage(0);
                return 0;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private static nint HandleControlColor(uint msg, nuint wParam)
    {
        nint hdc = (nint)wParam;
        uint textColor;

        switch (msg)
        {
            case WmCtlcoloredit:
                SetBkColor(hdc, 0x001B331Eu);   // deep green edit background
                textColor = 0x00C5E1C0u;        // pale green text
                SetTextColor(hdc, textColor);
                return _hbrControlBg;

            case WmCtlcolorlistbox:
                SetBkColor(hdc, 0x000D260Du);   // very deep green listbox background
                textColor = 0x00C5E1C0u;        // pale green text
                SetTextColor(hdc, textColor);
                return _hbrListBg;

            case WmCtlcolorstatic:
            default:
                SetBkColor(hdc, 0x002B4D1Eu);   // match window background
                textColor = 0x00B4D7A8u;        // light sage labels
                SetTextColor(hdc, textColor);
                return _hbrWindowBg;
        }
    }

    private static void BuildUi(nint hwnd)
    {
        CreateLabel(hwnd, "Check every", 12, 14, 66, 20);
        _intervalEdit = CreateWindowExW(
            0x00000200, "EDIT", DefaultIntervalSeconds.ToString(),
            0x50010080, 78, 10, 38, 24, hwnd, (nint)IdInterval, IntPtr.Zero, IntPtr.Zero);
        CreateLabel(hwnd, "sec", 120, 14, 24, 20);

        _addButton = CreateButton(hwnd, "Add...", 152, 8, 64, 28, IdAdd);
        _removeButton = CreateButton(hwnd, "Remove", 222, 8, 64, 28, IdRemove);
        _startButton = CreateButton(hwnd, "Start", 292, 8, 58, 28, IdStart);
        _stopButton = CreateButton(hwnd, "Stop", 356, 8, 58, 28, IdStop);
        EnableWindow(_stopButton, false);

        CreateLabel(hwnd, "Verify running every", 422, 14, 126, 20);
        _heartbeatEdit = CreateWindowExW(
            0x00000200, "EDIT", DefaultHeartbeatMinutes.ToString(),
            0x50010080, 550, 10, 36, 24, hwnd, (nint)IdHeartbeat, IntPtr.Zero, IntPtr.Zero);
        CreateLabel(hwnd, "min", 590, 14, 22, 20);

        CreateButton(hwnd, "About", 620, 8, 76, 28, IdAbout);  // right edge = 696 (12px margin)

        _setScriptButton = CreateButton(hwnd, "Set launch script...", 12, 42, 150, 28, IdSetScript);
        _clearScriptButton = CreateButton(hwnd, "Clear script", 168, 42, 110, 28, IdClearScript);

        // Port monitoring controls: the port to watch is typed into the "New port"
        // box and pushed into the list with the Add button, then follows the same
        // select/remove/set-script flow as the watched executables.
        _addPortButton = CreateButton(hwnd, "Add port", 286, 42, 88, 28, IdAddPort);
        _removePortButton = CreateButton(hwnd, "Remove port", 380, 42, 96, 28, IdRemovePort);
        _setPortScriptButton = CreateButton(hwnd, "Set port script...", 482, 42, 132, 28, IdSetPortScript);

        CreateLabel(hwnd, "New port (IP:Port)", 12, 74, 136, 18);
        _portEdit = CreateWindowExW(
            0x00000200, "EDIT", "127.0.0.1:80",
            0x50010080, 154, 72, 140, 24, hwnd, (nint)IdPortEdit, IntPtr.Zero, IntPtr.Zero);

        _logFileCheck = CreateWindowExW(
            0, "BUTTON", "Write log.txt",
            0x50010003, 300, 74, 140, 20, hwnd, (nint)IdLogFile, IntPtr.Zero, IntPtr.Zero);
        SendMessageW(_logFileCheck, BmSetcheck, (nint)1, IntPtr.Zero);

        _trayCheck = CreateWindowExW(
            0, "BUTTON", "System tray",
            0x50010003, 448, 74, 105, 20, hwnd, (nint)IdTrayEnable, IntPtr.Zero, IntPtr.Zero);
        _trayMinimizeCheck = CreateWindowExW(
            0, "BUTTON", "Minimize on close",
            0x50010003, 559, 74, 141, 20, hwnd, (nint)IdTrayMinimize, IntPtr.Zero, IntPtr.Zero);
        EnableWindow(_trayMinimizeCheck, false);  // only meaningful when a tray icon exists

        CreateLabel(hwnd, "Watched executables", 12, 104, 400, 18);
        _exeList = CreateWindowExW(
            0x00000200, "LISTBOX", "",
            0x50210141, 12, 124, 676, 104, hwnd, (nint)IdExeList, IntPtr.Zero, IntPtr.Zero);

        CreateLabel(hwnd, "Monitored ports", 12, 238, 400, 18);
        _portList = CreateWindowExW(
            0x00000200, "LISTBOX", "",
            0x50210141, 12, 260, 676, 84, hwnd, (nint)IdPortList, IntPtr.Zero, IntPtr.Zero);

        CreateLabel(hwnd, "Activity log", 12, 352, 200, 18);
        _logList = CreateWindowExW(
            0x00000200, "LISTBOX", "",
            0x50210141, 12, 374, 676, 88, hwnd, (nint)IdLogList, IntPtr.Zero, IntPtr.Zero);

        _statusLabel = CreateLabel(hwnd, "Stopped", 12, 472, 676, 20);
    }

    private static nint LoadAppIcon()
    {
        return MaterializeIcon(32);
    }

    // Materialize the embedded ICO and hand user32 a single rendered HICON.
    // CreateIconFromResourceEx expects exactly ONE image blob (the DIB/PNG body
    // of a frame), NOT the whole ICO container. Passing the whole multi-frame
    // file (as this used to) makes the call fail and return NULL on every
    // Windows version, which left both the window icon and the tray icon
    // invisible while the tooltip still worked. So first pick the frame whose
    // dimension is closest to the requested pixel size and slice it out.
    private static nint MaterializeIcon(int px)
    {
        byte[] ico = Convert.FromBase64String(IcoBase64);
        if (ico.Length < 22)
            return IntPtr.Zero;

        int count = ico[4] | (ico[5] << 8);
        int bestOff = -1, bestLen = 0, bestDelta = int.MaxValue;
        int largestOff = -1, largestLen = 0;
        int pos = 6;
        for (int i = 0; i < count && pos + 16 <= ico.Length; i++)
        {
            int w = ico[pos];                       // 0 encodes 256
            int size = ico[pos + 8] | (ico[pos + 9] << 8) | (ico[pos + 10] << 16) | (ico[pos + 11] << 24);
            int off = ico[pos + 12] | (ico[pos + 13] << 8) | (ico[pos + 14] << 16) | (ico[pos + 15] << 24);
            int dim = w == 0 ? 256 : w;
            int delta = Math.Abs(dim - px);
            if (delta < bestDelta) { bestDelta = delta; bestOff = off; bestLen = size; }
            if (size > largestLen) { largestOff = off; largestLen = size; }
            pos += 16;
        }

        if (bestOff < 0 || bestLen <= 0) { bestOff = largestOff; bestLen = largestLen; }
        if (bestOff < 0 || bestLen <= 0 || bestOff + bestLen > ico.Length)
            return IntPtr.Zero;

        var blob = new byte[bestLen];
        Array.Copy(ico, bestOff, blob, 0, bestLen);

        nint buffer = Marshal.AllocHGlobal(blob.Length);
        try
        {
            Marshal.Copy(blob, 0, buffer, blob.Length);
            // fBitMapOnly must be TRUE for these PNG-encoded frames: with FALSE the
            // call treats the blob as an AND/XOR icon resource and returns NULL.
            return CreateIconFromResourceEx(buffer, (uint)blob.Length, true, 0x00030000, px, px, 0);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    // ---------------------------------------------------------------------------
    // System tray
    // ---------------------------------------------------------------------------

    private static void CreateTrayIcon()
    {
        if (_hIconTray == IntPtr.Zero)
        {
            // Materialize the embedded ICO as a second HICON sized for the tray
            // (16x16). Kept separate from _hIconApp so each handle is destroyed
            // exactly once in WmDestroy (DestroyIcon on a shared handle would
            // leave the other window class with a dangling icon).
            _hIconTray = MaterializeIcon(16);

            if (_hIconTray == IntPtr.Zero)
            {
                // Extremely unlikely; fall back to the app icon handle (no DestroyIcon later).
                _hIconTray = _hIconApp;
            }
        }

        if (_hHookWnd == IntPtr.Zero)
            EnsureTrayHookWindow();

        AddOrUpdateTrayIcon();
    }

    // An invisible (zero-size) owner window with its own wndproc receives both
    // the uCallbackMessage from Shell_NotifyIcon and the WM_TASKBARCREATED
    // broadcast. A message-only window (HWND_MESSAGE) is not a valid broadcast
    // recipient, so a real hidden window is used.
    private static void EnsureTrayHookWindow()
    {
        var wc = new WndClassW
        {
            lpfnWndProc = TrayHookProcedurePtr,
            hInstance = GetModuleHandle(null),
            hCursor = LoadCursor(IntPtr.Zero, 32512),
            lpszClassName = "ProcessWatchdogTrayHook"
        };
        RegisterClassW(ref wc);   // same entry point the main window uses

        _hHookWnd = CreateWindowExW(
            0, "ProcessWatchdogTrayHook", "ProcessWatchdogTrayHook",
            0, 0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
    }

    private static void AddOrUpdateTrayIcon()
    {
        if (_hHookWnd == IntPtr.Zero)
            return;

        var data = new NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hHookWnd,
            uID = (uint)TrayIconId,
            uFlags = Shell_NotifyIcon_NIF_MESSAGE | Shell_NotifyIcon_NIF_ICON | Shell_NotifyIcon_NIF_TIP,
            uCallbackMessage = (uint)WmTrayMessage,
            hIcon = _hIconTray,
            szTooltip = "Regurgit8's Process Watchdog"
        };

        // If this fails (e.g. mid-Explorer-restart), the WM_TASKBARCREATED
        // broadcast re-triggers AddOrUpdateTrayIcon through the hook wndproc.
        Shell_NotifyIconW(Shell_NotifyIcon_NIM_ADD, ref data);
    }

    private static void RemoveTrayIcon()
    {
        if (_hHookWnd == IntPtr.Zero)
            return;

        var data = new NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hHookWnd,
            uID = (uint)TrayIconId
        };
        Shell_NotifyIconW(Shell_NotifyIcon_NIM_DELETE, ref data);
    }

    private static nint TrayHookProcedure(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        switch (msg)
        {
            case WmTrayMessage:
                // Shell_NotifyIcon sends the callback as:
                //   wParam = uID
                //   lParam = uEventID (WM_LBUTTONUP, WM_RBUTTONUP, ...)
                uint code = (uint)(lParam.ToInt64() & 0xFFFF);
                switch (code)
                {
                    case WmLbuttondblclk:
                        ShowTrayWindow();
                        break;

                    case WmLbuttonup:
                    case WmRbuttonup:
                    case WmContextmenu:
                        ShowTrayMenu();
                        break;
                }
                return 0;

            case WmTaskbarCreated:
                // Explorer restarted: the shell dropped the icon, so re-register it.
                AddOrUpdateTrayIcon();
                return 0;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private static void ShowTrayWindow()
    {
        if (IsIconic(_hwnd))
            ShowWindow(_hwnd, 9 /* SW_RESTORE */);
        else
            ShowWindow(_hwnd, 5 /* SW_SHOW */);
        SetForegroundWindow(_hwnd);
    }

    private static void ShowTrayMenu()
    {
        nint menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
            return;

        try
        {
            AppendMenuW(menu, MfString, (nint)IdTrayOpen, "Open");
            AppendMenuW(menu, MfSeparator, 0, "");
            AppendMenuW(menu, MfString, (nint)IdTrayStart, "Start watchdog");
            AppendMenuW(menu, MfString, (nint)IdTrayStop, "Stop watchdog");
            if (_monitoring)
            {
                EnableMenuItem(menu, (uint)IdTrayStop, MfEnabled);
                EnableMenuItem(menu, (uint)IdTrayStart, MfGrayed);
            }
            else
            {
                EnableMenuItem(menu, (uint)IdTrayStart, MfEnabled);
                EnableMenuItem(menu, (uint)IdTrayStop, MfGrayed);
            }
            AppendMenuW(menu, MfSeparator, 0, "");
            AppendMenuW(menu, MfString, (nint)IdTrayLog, "Open log.txt");
            AppendMenuW(menu, MfSeparator, 0, "");
            AppendMenuW(menu, MfString, (nint)IdTrayExit, "Exit");

            // Standard tray-icon menu recipe. The tray callback fires while the
            // shell owns the foreground, so bring the tray-owning window to the
            // foreground first — otherwise TrackPopupMenu cannot engage the
            // keyboard/mouse capture and the menu won't react to clicks.
            // TPM_RIGHTBUTTON lets the same right button select items, and
            // TPM_RETURNCMD returns the chosen command id directly.
            GetCursorPos(out Point cursor);
            SetForegroundWindow(_hHookWnd);
            int id = (int)TrackPopupMenu(
                menu,
                TpmRightbutton | TpmLeftalign | TpmBottomalign | TpmReturncmd,
                cursor.x, cursor.y, 0, _hHookWnd, IntPtr.Zero);
            if (id != 0)
                DispatchTrayCommand(id);
        }
        finally
        {
            DestroyMenu(menu);
        }

        // Standard menu-dismissal step so the menu releases capture cleanly.
        PostMessageW(_hHookWnd, 0 /* WM_NULL */, 0, IntPtr.Zero);
    }

    private static void DispatchTrayCommand(int id)
    {
        switch (id)
        {
            case IdTrayOpen: ShowTrayWindow(); break;
            case IdTrayStart: StartMonitoring(showEmptyWarning: true); break;
            case IdTrayStop: StopMonitoring(); break;
            case IdTrayLog: OpenLogFile(); break;
            case IdTrayExit: ExitApplication(); break;
        }
    }

    private static void ExitApplication()
    {
        _forceExit = true;
        PostMessageW(_hwnd, (uint)WmClose, 0, IntPtr.Zero);
    }

    private static void OpenLogFile()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _logPath,
                UseShellExecute = true,
		Verb = "open"
            });
        }
        catch (Exception ex)
        {
            MessageBoxW(_hwnd, ex.Message, "Regurgit8's Process Watchdog", 0x00000010);
        }
    }

    private static bool IsTrayEnabled()
    {
        if (_trayCheck == IntPtr.Zero)
            return false;

        return (int)SendMessageW(_trayCheck, BmGetcheck, IntPtr.Zero, IntPtr.Zero) != 0;
    }

    private static bool IsMinimizeToTrayEnabled()
    {
        if (_trayMinimizeCheck == IntPtr.Zero)
            return false;

        return (int)SendMessageW(_trayMinimizeCheck, BmGetcheck, IntPtr.Zero, IntPtr.Zero) != 0;
    }

    private static void HandleTrayEnableToggled()
    {
        if (IsTrayEnabled())
        {
            CreateTrayIcon();
        }
        else
        {
            RemoveTrayIcon();
            if (_hHookWnd != IntPtr.Zero)
            {
                DestroyWindow(_hHookWnd);
                _hHookWnd = IntPtr.Zero;
            }

            // Never strand the app hidden with no tray icon to bring it back.
            if (!IsWindowVisible(_hwnd))
                ShowTrayWindow();
        }

        EnableWindow(_trayMinimizeCheck, IsTrayEnabled());
        SaveConfig();
    }

    private static nint CreateLabel(nint parent, string text, int x, int y, int w, int h)
    {
        return CreateWindowExW(
            0, "STATIC", text,
            0x50000000, x, y, w, h, parent, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
    }

    private static nint CreateButton(nint parent, string text, int x, int y, int w, int h, int id)
    {
        return CreateWindowExW(
            0, "BUTTON", text,
            0x50010000, x, y, w, h, parent, (nint)id, IntPtr.Zero, IntPtr.Zero);
    }

    // ---- About box (captioned GDI-painted popup, toggled by the About button) ----

    private static void ToggleAbout()
    {
        if (_hAboutWnd != 0)
        {
            // Second click tears the popup down; its WmDestroy frees icon + font.
            DestroyWindow(_hAboutWnd);
            return;
        }

        _aboutText = AboutText;
        _aboutSide = MeasureAboutSide();

        if (_hAboutIcon == 0)
            _hAboutIcon = MaterializeIcon(48);

        RegisterAboutClassIfNeeded();

        var rc = new Rect();
        var origin = new Point();
        GetClientRect(_hwnd, out rc);
        if (!ClientToScreen(_hwnd, ref origin))
            origin = new Point { x = 80, y = 80 };

        // _aboutSide is the client (painted) square; grow it by the title bar
        // and frame so the finished window shows exactly that square, then
        // centre the outer window inside the main window.
        var outer = new Rect { Left = 0, Top = 0, Right = _aboutSide, Bottom = _aboutSide };
        AdjustWindowRectEx(ref outer, AboutWindowStyle, false, 0);
        int winW = Math.Max(1, outer.Right - outer.Left);
        int winH = Math.Max(1, outer.Bottom - outer.Top);

        int x = origin.x + Math.Max(0, (rc.Right - winW) / 2);
        int y = origin.y + Math.Max(0, (rc.Bottom - winH) / 3);

        _hAboutWnd = CreateWindowExW(
            0,
            AboutWindowClass,
            "About",
            AboutWindowStyle,
            x, y, winW, winH,
            _hwnd, IntPtr.Zero,               // owner: sits above the main window, no taskbar button
            _aboutInstance != 0 ? _aboutInstance : GetModuleHandle(null),
            IntPtr.Zero);
        if (_hAboutWnd == 0)
            throw new Exception("Could not create the About window.");

        ShowWindow(_hAboutWnd, 5);          // SW_SHOW
        UpdateWindow(_hAboutWnd);

        // Reset the caret/selection for the new popup, then hand the popup keyboard
        // focus: WM_KEYDOWN then arrives in AboutWindowProc and the caret can move
        // with the arrows (Shift extends the selection).
        _aboutCaret = 0;
        _aboutAnchor = 0;
        _aboutDrag = false;
        _aboutShift = false;
        _aboutCtrl = false;
        _aboutCaretOn = true;
        _aboutCacheW = 0;
        _aboutCacheH = 0;
        _aboutCacheDirty = true;
        SetFocus(_hAboutWnd);
    }

    private static int MeasureAboutSide()
    {
        // GetDC needs a real window handle; the main window is our host.
        nint dc = GetDC(_hwnd);
        if (dc == 0)
            return 280;
        try
        {
            // Measure with the same font the popup paints with, so the square
            // we size here is the square the text actually needs.
            EnsureAboutFont();
            if (_hAboutFont != 0)
                SelectObject(dc, _hAboutFont);

            int side = 280;
            int height = 0;
            while (true)
            {
                height = LayoutAboutText(dc, side - AboutTextLeft - 14);
                int needed = Math.Max(AboutIconLeft + AboutIconSide + 14,
                    Math.Max(_aboutMaxRight + 14, height + 28));
                if (needed <= side || side >= 560)
                    break;
                side = Math.Min(560, Math.Max(side + 16, needed));
            }

            // Centre the wrapped block vertically, the same way the icon is centred.
            _aboutTextTop = Math.Max(14, (side - height) / 2);
            return side;
        }
        finally
        {
            ReleaseDC(_hwnd, dc);
        }
    }

    private static void EnsureAboutFont()
    {
        if (_hAboutFont != 0)
            return;
        _hAboutFont = CreateFontW(
            -12, 0, 0, 0, 400, 0, 0, 0, 0, 0, 0, 3, 0, "Segoe UI");
        if (_hAboutFont == 0)
        {
            _hAboutFont = GetStockObject(13);   // DEFAULT_GUI_FONT
            _aboutFontIsStock = true;
        }
    }

    private static void ReleaseAboutFont()
    {
        if (_hAboutFont != 0)
        {
            if (!_aboutFontIsStock)
                DeleteObject(_hAboutFont);
            _hAboutFont = 0;
            _aboutFontIsStock = false;
        }
    }

    private static void RegisterAboutClassIfNeeded()
    {
        if (_aboutClassRegistered)
            return;

        var wc = new WndClassW
        {
            lpfnWndProc = AboutWindowProcPtr,
            hInstance = GetModuleHandle(null),
            hIcon = _hAboutIcon,
            lpszClassName = AboutWindowClass,
            hCursor = LoadCursor(IntPtr.Zero, 32512),
            hbrBackground = _hbrAboutBg
        };
        RegisterClassW(ref wc);
        _aboutInstance = wc.hInstance;
        _aboutClassRegistered = true;
    }

    private static nint AboutWindowProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        switch (msg)
        {
            case WmPaint:
            {
                PaintStruct ps;
                if (!BeginPaint(hwnd, out ps))
                    return 0;

                Rect client;
                GetClientRect(hwnd, out client);
                int w = Math.Max(1, client.Right - client.Left);
                int h = Math.Max(1, client.Bottom - client.Top);

                // Compose (or reuse) the off-screen box, blit it over the window,
                // then paint the blinking caret on top. No erase step runs here,
                // so the icon and the text are never caught half redrawn and the
                // popup stops flashing on every blink/drag.
                if (EnsureAboutCache(ps.hdc, w, h))
                    BitBlt(ps.hdc, 0, 0, w, h, _aboutCacheDc, 0, 0, SrcCopy);
                else
                    RenderAboutBox(ps.hdc, w, h);   // no buffer: draw straight through
                DrawAboutCaret(ps.hdc);

                EndPaint(hwnd, ref ps);
                return 0;
            }

            case WmLbuttondown:   // start a selection drag: anchor + caret at the click
            {
                // lParam = MAKELPARAM(x, y): decode the packed words, never
                // dereference them (that read an unmapped address and crashed).
                Point pt = PointFromLParam(lParam);
                _aboutCaret = AboutHitCaret(pt.x, pt.y);
                _aboutAnchor = _aboutCaret;
                _aboutDrag = true;
                SetCapture(hwnd);   // keep dragging outside the box
                SetFocus(hwnd);     // a click also takes the keyboard: Ctrl+C next
                InvalidateAboutContent();
                return 0;
            }

            case WmMousemoveMsg:  // dragging the left button moves the caret
            {
                if (!_aboutDrag)
                    return 0;
                Point pt = PointFromLParam(lParam);
                int hit = AboutHitCaret(pt.x, pt.y);
                if (hit != _aboutCaret)   // only recompose when the selection moved
                {
                    _aboutCaret = hit;
                    InvalidateAboutContent();
                }
                return 0;
            }

            case WmLbuttonupMsg:
                if (_aboutDrag)
                {
                    _aboutDrag = false;
                    ReleaseCapture();
                }
                return 0;

            case WmRbuttonup:     // right-click: Copy / Select All menu
            {
                // Coordinates arrive client-relative; the menu wants screen
                // coordinates. A coordinate-bearing WM_CONTEXTMENU may follow
                // for this same click (the system raises it from the default
                // right-button handling) and is ignored below, so exactly one
                // menu is shown.
                Point pt = PointFromLParam(lParam);
                if (pt.x < 0 || pt.y < 0 || !ClientToScreen(hwnd, ref pt))
                    GetCursorPos(out pt);
                ShowAboutMenu(hwnd, pt);
                return 0;
            }

            case WmContextmenu:   // keyboard invocation (Shift+F10 / Menu key)
            {
                Point pt = PointFromLParam(lParam);
                if (pt.x >= 0 && pt.y >= 0)
                    return 0;   // mouse click: already handled by WM_RBUTTONUP
                // Anchor the menu on the text block, not on the stale pointer.
                pt = new Point { x = AboutTextLeft, y = _aboutTextTop };
                if (!ClientToScreen(hwnd, ref pt))
                    GetCursorPos(out pt);
                ShowAboutMenu(hwnd, pt);
                return 0;
            }

            case WmSetcursor:     // WM_SETCURSOR
                // An I-beam over the text says "this is selectable" before the
                // user ever tries to drag; the icon area keeps the arrow.
                if ((lParam.ToInt64() & 0xFFFF) == 1 /* HTCLIENT */)
                {
                    Point pt;
                    if (GetCursorPos(out pt))
                    {
                        ScreenToClient(hwnd, ref pt);
                        SetCursor(LoadCursor(IntPtr.Zero, pt.x >= AboutTextLeft ? 32513 /* IDC_IBEAM */ : 32512 /* IDC_ARROW */));
                        return 1;
                    }
                }
                return DefWindowProcW(hwnd, msg, wParam, lParam);

            case WmKeydownMsg:
                AboutKeyDown((int)wParam);
                return 0;

            case WmKeyupMsg:
                if ((int)wParam == VkShift)
                    _aboutShift = false;
                else if ((int)wParam == VkControl)
                    _aboutCtrl = false;
                return 0;

            case WmSetfocusMsg:
                _aboutCaretOn = true;
                // NULL callback: WM_TIMER lands in this wndproc with
                // AboutCaretTimerId in wParam. A non-null function pointer here
                // would make user32 call that bogus address when the timer
                // fires and take the process down with it.
                SetTimer(hwnd, AboutCaretTimerId, AboutCaretBlinkMs, IntPtr.Zero);
                InvalidateAboutCaret();
                return 0;

            case WmKillfocusMsg:
                _aboutCaretOn = false;
                _aboutShift = false;
                _aboutCtrl = false;
                if (_aboutDrag)
                {
                    _aboutDrag = false;
                    ReleaseCapture();
                }
                KillTimer(hwnd, AboutCaretTimerId);
                InvalidateAboutCaret();
                return 0;

            case WmTimer:
                // Caret blink, armed by WM_SETFOCUS. wParam carries the timer
                // id, so timers of other windows are ignored. Only the caret
                // column is invalidated: the box behind it comes straight out
                // of the off-screen buffer, so a blink touches a few pixels.
                if (wParam == (nuint)AboutCaretTimerId)
                {
                    _aboutCaretOn = !_aboutCaretOn;
                    InvalidateAboutCaret();
                }
                return 0;

            case WmClose:
                DestroyWindow(hwnd);
                return 0;

            case WmEraseBkgnd:
                // WM_PAINT blits a buffer that already contains the background,
                // so erasing here would only clear the square and let the icon
                // and text repaint visibly underneath — the flash users saw.
                return 1;   // "already erased": no background work

            case WmDestroy:
                // The icon and font stay alive for the process lifetime on purpose:
                // the registered About window class still references hIcon, so freeing
                // it here would leave that class with a dangling handle and the next
                // popup would fault.
                KillTimer(hwnd, AboutCaretTimerId);
                if (_aboutDrag)
                {
                    _aboutDrag = false;
                    ReleaseCapture();
                }
                ReleaseAboutCaches();   // off-screen icon + box bitmaps
                _aboutCaretOn = false;
                _aboutShift = false;
                _aboutCtrl = false;
                _hAboutWnd = 0;
                return 0;

            default:
                return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    // ---- About popup double buffer + context menu --------------------------
    //
    // The box is composed into an off-screen bitmap (background + icon + text,
    // including any selection highlight) and blitted on every WM_PAINT. Only the
    // blinking caret is drawn on top of the blit, so a blink copies a few pixels
    // instead of erasing the square and redrawing 9000 icon pixels — the old
    // full-window erase/repaint cycle is what made the popup flash.

    // Compose or reuse the off-screen box; false when no buffer could be made.
    private static bool EnsureAboutCache(nint refDc, int w, int h)
    {
        if (_aboutCacheDc == 0 || _aboutCacheBmp == 0 || w != _aboutCacheW || h != _aboutCacheH)
        {
            ReleaseAboutCacheBuffer();
            _aboutCacheDc = CreateCompatibleDC(refDc);
            _aboutCacheBmp = CreateCompatibleBitmap(refDc, w, h);
            if (_aboutCacheDc == 0 || _aboutCacheBmp == 0)
            {
                if (_aboutCacheBmp != 0) { DeleteObject(_aboutCacheBmp); _aboutCacheBmp = 0; }
                if (_aboutCacheDc != 0) { DeleteDC(_aboutCacheDc); _aboutCacheDc = 0; }
                return false;
            }
            _aboutCacheBmpOld = SelectObject(_aboutCacheDc, _aboutCacheBmp);
            _aboutCacheW = w;
            _aboutCacheH = h;
            _aboutCacheDirty = true;
        }

        if (_aboutCacheDirty)
        {
            RenderAboutBox(_aboutCacheDc, w, h);
            _aboutCacheDirty = false;
        }
        return true;
    }

    // Background + icon + wrapped text into any DC (the buffer, or the window
    // itself when the buffer could not be created).
    private static void RenderAboutBox(nint hdc, int w, int h)
    {
        var rc = new Rect { Left = 0, Top = 0, Right = w, Bottom = h };
        FillRect(hdc, ref rc, _hbrAboutBg);

        if (_hAboutIcon != 0 && EnsureAboutIconBuffer(hdc))
            BitBlt(hdc, AboutIconLeft, (h - AboutIconSide) / 2, AboutIconSide, AboutIconSide,
                _aboutIconDc, 0, 0, SrcCopy);

        if (_hAboutFont == 0)
            EnsureAboutFont();
        nint prev = (_hAboutFont != 0) ? SelectObject(hdc, _hAboutFont) : 0;
        SetBkMode(hdc, BkTransparent);
        SetBkColor(hdc, AboutBkColor);
        for (int li = 0; li < _aboutLineStart.Count; li++)
            DrawAboutLine(hdc, li);
        if (prev != 0)
            SelectObject(hdc, prev);
    }

    // The 96x96 icon only has to be decoded once per popup: keep it in its own
    // bitmap and blit it into the box, instead of replaying 9216 SetPixel calls
    // on every recompose. Transparent source pixels are pre-filled with the box
    // background so the blit needs no mask.
    private static bool EnsureAboutIconBuffer(nint refDc)
    {
        if (_aboutIconDc != 0 && _aboutIconBmp != 0)
            return true;

        _aboutIconDc = CreateCompatibleDC(refDc);
        _aboutIconBmp = CreateCompatibleBitmap(refDc, AboutIconSide, AboutIconSide);
        if (_aboutIconDc == 0 || _aboutIconBmp == 0)
        {
            if (_aboutIconBmp != 0) { DeleteObject(_aboutIconBmp); _aboutIconBmp = 0; }
            if (_aboutIconDc != 0) { DeleteDC(_aboutIconDc); _aboutIconDc = 0; }
            return false;
        }
        _aboutIconBmpOld = SelectObject(_aboutIconDc, _aboutIconBmp);

        if (_iconPixels == null)
            _iconPixels = Convert.FromBase64String(IconPixelsBase64);
        int scale = AboutIconSide / AboutIconSource;   // 2x nearest neighbour
        var rc = new Rect { Left = 0, Top = 0, Right = AboutIconSide, Bottom = AboutIconSide };
        FillRect(_aboutIconDc, ref rc, _hbrAboutBg);
        for (int iy = 0; iy < AboutIconSide; iy++)
        {
            for (int ix = 0; ix < AboutIconSide; ix++)
            {
                int idx = (((iy / scale) * AboutIconSource) + (ix / scale)) * 4;
                if ((_iconPixels[idx + 3] & 0xFF) < 128)
                    continue;
                uint c = (uint)(_iconPixels[idx]) | ((uint)(_iconPixels[idx + 1]) << 8) | ((uint)(_iconPixels[idx + 2]) << 16);
                SetPixel(_aboutIconDc, ix, iy, c);
            }
        }
        return true;
    }

    private static void ReleaseAboutCacheBuffer()
    {
        if (_aboutCacheDc != 0)
        {
            if (_aboutCacheBmpOld != 0)
                SelectObject(_aboutCacheDc, _aboutCacheBmpOld);
            if (_aboutCacheBmp != 0)
                DeleteObject(_aboutCacheBmp);
            DeleteDC(_aboutCacheDc);
        }
        _aboutCacheDc = 0;
        _aboutCacheBmp = 0;
        _aboutCacheBmpOld = 0;
        _aboutCacheW = 0;
        _aboutCacheH = 0;
    }

    private static void ReleaseAboutCaches()
    {
        ReleaseAboutCacheBuffer();
        if (_aboutIconDc != 0)
        {
            if (_aboutIconBmpOld != 0)
                SelectObject(_aboutIconDc, _aboutIconBmpOld);
            if (_aboutIconBmp != 0)
                DeleteObject(_aboutIconBmp);
            DeleteDC(_aboutIconDc);
        }
        _aboutIconDc = 0;
        _aboutIconBmp = 0;
        _aboutIconBmpOld = 0;
        _aboutCacheDirty = true;
    }

    // The text (selection highlight) changed: recompose the buffer and repaint
    // without asking Windows to erase first — the blit covers every pixel, and
    // the erase is what produced the flash.
    private static void InvalidateAboutContent()
    {
        _aboutCacheDirty = true;
        if (_hAboutWnd != 0)
            InvalidateRect(_hAboutWnd, IntPtr.Zero, 0);
    }

    // The caret blink only changes the 3px caret column.
    private static void InvalidateAboutCaret()
    {
        if (_hAboutWnd == 0)
            return;

        int x = AboutCaretColumnX();
        int top = AboutCaretTop();
        if (x < 0 || top < 0)
        {
            InvalidateRect(_hAboutWnd, IntPtr.Zero, 0);
            return;
        }
        var rc = new Rect { Left = x - 1, Top = top - 1, Right = x + 3, Bottom = top + _aboutLineHeight + 1 };
        InvalidateRectRect(_hAboutWnd, ref rc, 0);
    }

    // Right-click (or Shift+F10) menu: the discoverable way to copy the text.
    private static void ShowAboutMenu(nint hwnd, Point pt)
    {
        nint menu = CreatePopupMenu();
        if (menu == 0)
            return;

        try
        {
            bool hasSelection = _aboutAnchor != _aboutCaret;
            AppendMenuW(menu, MfString, (nint)IdAboutCopy, hasSelection ? "Copy\tCtrl+C" : "Copy all\tCtrl+C");
            AppendMenuW(menu, MfSeparator, 0, "");
            AppendMenuW(menu, MfString, (nint)IdAboutSelectAll, "Select all\tCtrl+A");

            SetForegroundWindow(hwnd);
            int id = (int)TrackPopupMenu(
                menu,
                TpmRightbutton | TpmLeftalign | TpmReturncmd,
                pt.x, pt.y, 0, hwnd, IntPtr.Zero);

            if (id == IdAboutCopy)
                AboutCopyToClipboard();
            else if (id == IdAboutSelectAll)
            {
                _aboutAnchor = 0;
                _aboutCaret = _aboutText.Length;
                InvalidateAboutContent();
            }
        }
        finally
        {
            DestroyMenu(menu);
        }

        // Standard menu-dismissal step so the menu releases capture cleanly.
        PostMessageW(hwnd, 0 /* WM_NULL */, 0, IntPtr.Zero);
    }

    // ---- About popup text selection ---------------------------------------
    //
    // The About box is a captioned WS_POPUP with its own wndproc, so selection
    // is ours to implement: word-wrap the text with the popup font, remember
    // the exact x position of every character (measured with DrawTextW itself,
    // so the caret and the highlight cannot drift away from the glyphs), and
    // repaint on demand. The highlight is a solid FillRect of the selection
    // brush behind the glyphs, which is what the selection colour is for: the
    // earlier two-pass OPAQUE DrawTextW set the selection colour on the *text*
    // attribute and left the background on the box colour, so the highlight was
    // invisible and the text looked unselectable.

    // Word-wraps _aboutText into lines that fit maxWidth and fills the layout
    // arrays; returns the pixel height of the wrapped block.
    private static int LayoutAboutText(nint dc, int maxWidth)
    {
        _aboutLineStart.Clear();
        _aboutLineEnd.Clear();
        _aboutLineTop.Clear();
        _aboutLineRight.Clear();
        _aboutCharX = new int[Math.Max(_aboutText.Length, 1)];
        for (int ci = 0; ci < _aboutCharX.Length; ci++)
            _aboutCharX[ci] = -1;

        _aboutLineHeight = MeasureAboutLineHeight(dc);
        int n = _aboutText.Length;
        int lineStart = 0;
        int lineEnd = 0;
        int i = 0;

        while (i < n)
        {
            char c = _aboutText[i];
            if (c == '\n')
            {
                FlushAboutLine(dc, lineStart, lineEnd);
                lineStart = i + 1;
                lineEnd = lineStart;
                i++;
                continue;
            }
            if (c == ' ')
            {
                i++;
                continue;
            }

            int wordStart = i;
            while (i < n && _aboutText[i] != ' ' && _aboutText[i] != '\n')
                i++;
            int wordEnd = i;

            if (wordStart > lineStart && MeasureAboutWidth(dc, lineStart, wordEnd) > maxWidth)
            {
                FlushAboutLine(dc, lineStart, lineEnd);
                lineStart = wordStart;
                lineEnd = wordEnd;
            }
            else
            {
                lineEnd = wordEnd;
            }
        }
        FlushAboutLine(dc, lineStart, lineEnd);

        _aboutMaxRight = AboutTextLeft;
        for (int li = 0; li < _aboutLineStart.Count; li++)
            if (_aboutLineRight[li] > _aboutMaxRight)
                _aboutMaxRight = _aboutLineRight[li];

        return _aboutLineStart.Count * _aboutLineHeight;
    }

    // Height of one line in the popup font: draw a probe line and read the
    // bounding box DrawTextW reports back.
    private static int MeasureAboutLineHeight(nint dc)
    {
        Rect rc = new Rect { Left = 0, Top = 0, Right = 1000, Bottom = 1000 };
        DrawTextW(dc, "Hxg", -1, ref rc,
            DtLeft | DtTop | DtWordBreak | DtNoPrefix | DtCalcRect);
        int h = rc.Bottom - rc.Top;
        return h > 4 && h <= 64 ? h : 16;
    }

    // Width of _aboutText[start, end) in the popup font, measured with the very
    // call the popup draws with, so caret and glyphs agree to the pixel.
    private static int MeasureAboutWidth(nint dc, int start, int end)
    {
        if (start >= end)
            return 0;
        Rect rc = new Rect { Left = 0, Top = 0, Right = 1000, Bottom = 1000 };
        DrawTextW(dc, _aboutText.Substring(start, end - start), -1, ref rc,
            DtLeft | DtTop | DtWordBreak | DtNoPrefix | DtCalcRect);
        return rc.Right;
    }

    // Finalise one wrapped line: remember its character range and the x of every
    // character inside it.
    private static void FlushAboutLine(nint dc, int start, int end)
    {
        if (start > end)
            end = start;
        _aboutLineStart.Add(start);
        _aboutLineEnd.Add(end);
        _aboutLineTop.Add((_aboutLineStart.Count - 1) * _aboutLineHeight);
        int right = AboutTextLeft + MeasureAboutWidth(dc, start, end);
        _aboutLineRight.Add(right);
        for (int k = start; k < end; k++)
            _aboutCharX[k] = AboutTextLeft + MeasureAboutWidth(dc, start, k);
    }

    private static void DrawAboutLine(nint hdc, int li)
    {
        int s = _aboutLineStart[li];
        int e = _aboutLineEnd[li];
        if (s >= e)
            return;

        int top = _aboutTextTop + _aboutLineTop[li];
        int right = _aboutLineRight[li];

        int selA = _aboutAnchor < _aboutCaret ? _aboutAnchor : _aboutCaret;
        int selB = _aboutAnchor > _aboutCaret ? _aboutAnchor : _aboutCaret;

        if (selA != selB && selA < e && selB > s)
        {
            int hs = selA > s ? selA : s;
            int he = selB < e ? selB : e;
            int left = AboutXAt(hs, s, e, right);
            int selRight = AboutXAt(he, s, e, right);
            if (selRight <= left)
                selRight = left + 1;

            var hrc = new Rect { Left = left, Top = top, Right = selRight, Bottom = top + _aboutLineHeight };
            FillRect(hdc, ref hrc, _hbrAboutSel);
        }

        SetBkMode(hdc, BkTransparent);
        SetTextColor(hdc, AboutTextColor);
        var trc = new Rect { Left = AboutTextLeft, Top = top, Right = right, Bottom = top + _aboutLineHeight };
        DrawTextW(hdc, _aboutText.Substring(s, e - s), -1, ref trc,
            DtLeft | DtTop | DtWordBreak | DtNoPrefix);
    }

    private static void DrawAboutCaret(nint hdc)
    {
        int x = AboutCaretColumnX();
        if (x < 0 || !_aboutCaretOn || _hAboutWnd == 0)
            return;
        int li = AboutCaretLine();
        if (li < 0)
            return;
        int top = _aboutTextTop + _aboutLineTop[li];
        for (int dy = 0; dy < _aboutLineHeight - 1; dy++)
        {
            SetPixel(hdc, x, top + dy, AboutTextColor);
            SetPixel(hdc, x + 1, top + dy, AboutTextColor);
        }
    }

    private static int AboutCaretLine()
    {
        for (int li = 0; li < _aboutLineStart.Count; li++)
            if (_aboutLineStart[li] <= _aboutCaret && _aboutCaret <= _aboutLineEnd[li])
                return li;
        return -1;
    }

    private static int AboutCaretColumnX()
    {
        if (_aboutAnchor != _aboutCaret)
            return -1;
        int li = AboutCaretLine();
        if (li < 0 || li >= _aboutLineEnd.Count || li >= _aboutLineRight.Count)
            return -1;
        if (_aboutCaret >= _aboutLineEnd[li])
            return _aboutLineRight[li];
        if (_aboutCaret >= 0 && _aboutCaret < _aboutCharX.Length && _aboutCharX[_aboutCaret] >= 0)
            return _aboutCharX[_aboutCaret];
        return _aboutLineRight[li];
    }

    private static int AboutCaretTop()
    {
        int li = AboutCaretLine();
        if (li < 0 || li >= _aboutLineTop.Count)
            return -1;
        return _aboutTextTop + _aboutLineTop[li];
    }

    private static int AboutXAt(int k, int lineStart, int lineEnd, int lineRight)
    {
        if (k <= lineStart)
            return AboutTextLeft;
        if (k >= lineEnd)
            return lineRight;
        if (k >= 0 && k < _aboutCharX.Length && _aboutCharX[k] >= 0)
            return _aboutCharX[k];
        for (int i = k; i < lineEnd; i++)
            if (i >= 0 && i < _aboutCharX.Length && _aboutCharX[i] >= 0)
                return _aboutCharX[i];
        return lineRight;
    }

    // Client coordinates -> caret index: pick the line, then the character cell
    // the pointer falls in (past the middle of a cell moves to the next glyph).
    private static int AboutHitCaret(int x, int y)
    {
        if (_aboutLineStart.Count == 0)
            return 0;

        int li = 0;
        while (li < _aboutLineStart.Count - 1 &&
            y > _aboutTextTop + _aboutLineTop[li] + _aboutLineHeight)
            li++;

        int s = _aboutLineStart[li];
        int e = _aboutLineEnd[li];
        if (s >= e)
            return s;

        int best = s;
        for (int k = s; k < e; k++)
        {
            int cx = _aboutCharX[k];
            if (cx >= 0 && x >= cx)
                best = k;
        }

        if (_aboutCharX[best] < 0)
            return s;

        int rightEdge = (best + 1 < e) ? _aboutCharX[best + 1] : _aboutLineRight[li];
        if (x > (_aboutCharX[best] + rightEdge) / 2)
            best++;
        return best;
    }

    // Mouse messages pack their coordinates into lParam (x in the low word,
    // y in the high word, both signed 16-bit values). Treating that value as a
    // pointer to a POINT struct reads an unmapped address and crashes the app.
    private static Point PointFromLParam(nint lParam)
    {
        long packed = lParam.ToInt64();
        int x = (int)(packed & 0xFFFF);
        int y = (int)((packed >> 16) & 0xFFFF);
        if (x >= 0x8000)
            x -= 0x10000;
        if (y >= 0x8000)
            y -= 0x10000;
        return new Point { x = x, y = y };
    }

    // Ctrl+C: put the selected text (or the whole About text when nothing is
    // selected) on the Windows clipboard as Unicode text.
    private static void AboutCopyToClipboard()
    {
        int selA = Math.Min(_aboutAnchor, _aboutCaret);
        int selB = Math.Max(_aboutAnchor, _aboutCaret);
        string text = selA == selB ? _aboutText : _aboutText[selA..selB];
        if (text.Length == 0 || !OpenClipboard(_hAboutWnd))
            return;

        nint hMem = 0;
        bool handedOver = false;
        try
        {
            EmptyClipboard();
            hMem = GlobalAlloc(GmemMoveable, (nuint)((text.Length + 1) * 2));
            if (hMem == 0)
                return;

            nint buffer = GlobalLock(hMem);
            if (buffer == 0)
                return;

            Marshal.Copy(text.ToCharArray(), 0, buffer, text.Length);
            Marshal.WriteInt16(buffer, text.Length * 2, 0);   // UTF-16 NUL terminator
            GlobalUnlock(hMem);

            // On success the system owns the block; on failure it is ours to free.
            handedOver = SetClipboardData(CfUnicodeText, hMem) != 0;
        }
        finally
        {
            if (hMem != 0 && !handedOver)
                GlobalFree(hMem);
            CloseClipboard();
        }
    }

    private static void AboutKeyDown(int vk)
    {
        int n = _aboutText.Length;
        int k = _aboutCaret;

        switch (vk)
        {
            case VkShift:
                _aboutShift = true;
                return;

            case VkControl:
                _aboutCtrl = true;
                return;

            case VkEscape:      // keyboard equivalent of the title bar X
                if (_hAboutWnd != 0)
                    DestroyWindow(_hAboutWnd);
                return;

            case VkC:           // Ctrl+C: selection (or the whole text) -> clipboard
                if (_aboutCtrl)
                    AboutCopyToClipboard();
                return;

            case VkA:           // Ctrl+A: select everything
                if (_aboutCtrl)
                {
                    _aboutAnchor = 0;
                    _aboutCaret = n;
                    InvalidateAboutContent();
                }
                return;

            case VkLeft:
                k = AboutStepLeft(k);
                break;
            case VkRight:
                k = AboutStepRight(k);
                break;
            case VkUp:
                k = AboutStepLine(-1);
                break;
            case VkDown:
                k = AboutStepLine(1);
                break;
            case VkHome:
                k = 0;
                break;
            case VkEnd:
                k = n;
                break;
            default:
                return;
        }

        if (k < 0)
            k = 0;
        if (k > n)
            k = n;
        _aboutCaret = k;
        if (!_aboutShift)
            _aboutAnchor = k;
        InvalidateAboutContent();
    }

    private static int AboutStepLeft(int k)
    {
        while (k > 0)
        {
            k--;
            if (AboutIsCaretStop(k))
                return k;
        }
        return 0;
    }

    private static int AboutStepRight(int k)
    {
        int n = _aboutText.Length;
        while (k < n)
        {
            k++;
            if (AboutIsCaretStop(k))
                return k;
        }
        return n;
    }

    // A caret stop is a drawn character or a line boundary: the caret must be
    // able to sit at the end of a line, where the next character (a space or a
    // newline) is not drawn at all.
    private static bool AboutIsCaretStop(int k)
    {
        if (k >= 0 && k < _aboutCharX.Length && _aboutCharX[k] >= 0)
            return true;
        for (int li = 0; li < _aboutLineStart.Count; li++)
            if (_aboutLineStart[li] == k || _aboutLineEnd[li] == k)
                return true;
        return false;
    }

    private static int AboutStepLine(int dir)
    {
        int li = AboutCaretLine();
        if (li < 0)
            return _aboutCaret;

        int target = li + dir;
        if (target < 0)
            target = 0;
        if (target >= _aboutLineStart.Count)
            target = _aboutLineStart.Count - 1;
        if (target == li)
            return _aboutCaret;

        int x = (_aboutCaret >= _aboutLineEnd[li]) ? _aboutLineRight[li] : _aboutCharX[_aboutCaret];
        if (x < 0)
            x = _aboutLineRight[li];
        return AboutHitCaret(x, _aboutTextTop + _aboutLineTop[target] + _aboutLineHeight / 2);
    }

    private static void HandleCommand(int id)
    {
        try
        {
            switch (id)
            {
                case IdAdd: AddExecutable(); break;
                case IdRemove: RemoveSelected(); break;
                case IdSetScript: SetLaunchScript(); break;
                case IdClearScript: ClearLaunchScript(); break;
                case IdStart: StartMonitoring(); break;
                case IdStop: StopMonitoring(); break;
                case IdAbout: ToggleAbout(); break;
                case IdAddPort: AddPort(); break;
                case IdRemovePort: RemoveSelectedPort(); break;
                case IdSetPortScript: SetPortScript(); break;
                case IdTrayEnable: HandleTrayEnableToggled(); break;
                case IdTrayMinimize: SaveConfig(); break;
            }
        }
        catch (Exception ex)
        {
            MessageBoxW(_hwnd, ex.Message, "Regurgit8's Process Watchdog", 0x00000010);
        }
    }

    private static void AddExecutable()
    {
        if (!TryPickFile(out string path, "Select executable to watch",
                "Executables (*.exe)", "*.exe",
                "All files (*.*)", "*.*"))
            return;

        if (FindEntryIndex(path) >= 0)
        {
            MessageBoxW(_hwnd, "That executable is already in the list.", "Regurgit8's Process Watchdog", 0x00000040);
            return;
        }

        var entry = new WatchEntry { ExePath = path };
        _entries.Add(entry);
        ListAddString(_exeList, FormatEntry(entry));
        SaveConfig();
        Log($"Added: {Path.GetFileName(path)}");
    }

    private static void RemoveSelected()
    {
        int index = (int)SendMessageW(_exeList, LbGetcursel, IntPtr.Zero, IntPtr.Zero);
        if (index < 0 || index >= _entries.Count)
            return;

        string removed = _entries[index].ExePath;
        _entries.RemoveAt(index);
        SendMessageW(_exeList, LbDeletestring, (nint)index, IntPtr.Zero);
        SaveConfig();
        Log($"Removed: {Path.GetFileName(removed)}");
    }

    private static void SetLaunchScript()
    {
        int index = (int)SendMessageW(_exeList, LbGetcursel, IntPtr.Zero, IntPtr.Zero);
        if (index < 0 || index >= _entries.Count)
        {
            MessageBoxW(_hwnd, "Select an executable first, then choose the batch file used to start it.", "Regurgit8's Process Watchdog", 0x00000040);
            return;
        }

        if (!TryPickFile(out string scriptPath, "Select launch script (.bat or .cmd)",
                "Batch files (*.bat;*.cmd)", "*.bat;*.cmd",
                "All files (*.*)", "*.*"))
            return;

        _entries[index].LaunchScript = scriptPath;
        RefreshListItem(index);
        SaveConfig();
        Log($"Launch script set for {Path.GetFileName(_entries[index].ExePath)}: {Path.GetFileName(scriptPath)}");
    }

    private static void ClearLaunchScript()
    {
        int index = (int)SendMessageW(_exeList, LbGetcursel, IntPtr.Zero, IntPtr.Zero);
        if (index < 0 || index >= _entries.Count)
        {
            MessageBoxW(_hwnd, "Select an executable first.", "Regurgit8's Process Watchdog", 0x00000040);
            return;
        }

        if (string.IsNullOrWhiteSpace(_entries[index].LaunchScript))
            return;

        _entries[index].LaunchScript = null;
        RefreshListItem(index);
        SaveConfig();
        Log($"Launch script cleared for {Path.GetFileName(_entries[index].ExePath)}.");
    }

    private static void RefreshListItem(int index)
    {
        SendMessageW(_exeList, LbDeletestring, (nint)index, IntPtr.Zero);
        ListInsertString(_exeList, index, FormatEntry(_entries[index]));
        SendMessageW(_exeList, LbSetcursel, (nint)index, IntPtr.Zero);
    }

    private static string FormatEntry(WatchEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.LaunchScript))
            return entry.ExePath;

        return $"{entry.ExePath}  [script: {entry.LaunchScript}]";
    }

    private static int FindEntryIndex(string exePath)
    {
        for (int i = 0; i < _entries.Count; i++)
        {
            if (string.Equals(_entries[i].ExePath, exePath, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    // ---- Port monitoring: the list flow mirrors the watched executables ----

    private static void AddPort()
    {
        if (!TryReadPortSpec(out string ipText, out uint address, out int port))
        {
            MessageBoxW(_hwnd, "Type the port to watch as ip:port into the New port box first.", "Regurgit8's Process Watchdog", 0x00000030);
            return;
        }

        if (FindPortIndex(ipText, port) >= 0)
        {
            MessageBoxW(_hwnd, "That port is already being monitored.", "Regurgit8's Process Watchdog", 0x00000040);
            return;
        }

        var entry = new PortEntry(ipText, address, port);
        _ports.Add(entry);
        ListAddString(_portList, FormatPortEntry(entry));
        SaveConfig();
        Log($"Monitoring port {ipText}:{port}.");
    }

    private static void RemoveSelectedPort()
    {
        int index = SelectedPortIndex();
        if (index < 0)
            return;

        PortEntry removed = _ports[index];
        _ports.RemoveAt(index);
        // A probe still in flight belongs to a port nobody watches any more.
        if (removed.ProbeSocket != 0)
            closesocket(removed.ProbeSocket);
        SendMessageW(_portList, LbDeletestring, (nint)index, IntPtr.Zero);
        SaveConfig();
        Log($"Stopped monitoring port {removed.IpText}:{removed.Port}.");
    }

    private static void SetPortScript()
    {
        int index = SelectedPortIndex();
        if (index < 0)
        {
            MessageBoxW(_hwnd, "Select a monitored port first.", "Regurgit8's Process Watchdog", 0x00000040);
            return;
        }

        if (!TryPickFile(out string scriptPath, "Select script to run when the port opens",
                "Batch files (*.bat;*.cmd)", "*.bat;*.cmd",
                "Executables (*.exe)", "*.exe",
                "All files (*.*)", "*.*"))
            return;

        _ports[index].TriggerScript = scriptPath;
        RefreshPortItem(index);
        SaveConfig();
        Log($"Trigger script set for port {_ports[index].IpText}:{_ports[index].Port}: {Path.GetFileName(scriptPath)}");
    }

    private static int SelectedPortIndex()
    {
        int index = (int)SendMessageW(_portList, LbGetcursel, IntPtr.Zero, IntPtr.Zero);
        return index >= 0 && index < _ports.Count ? index : -1;
    }

    private static void RefreshPortItem(int index)
    {
        SendMessageW(_portList, LbDeletestring, (nint)index, IntPtr.Zero);
        ListInsertString(_portList, index, FormatPortEntry(_ports[index]));
        SendMessageW(_portList, LbSetcursel, (nint)index, IntPtr.Zero);
    }

    // The live state is part of the caption, so the listbox doubles as the readout
    // of what the probe found. It only changes when a transition is noticed.
    private static string FormatPortEntry(PortEntry entry)
    {
        string state = $"{entry.IpText}:{entry.Port}  ({(entry.Open ? "open" : "closed")})";
        return string.IsNullOrWhiteSpace(entry.TriggerScript)
            ? state
            : $"{state}  [script: {entry.TriggerScript}]";
    }

    private static int FindPortIndex(string ipText, int port)
    {
        for (int i = 0; i < _ports.Count; i++)
        {
            if (_ports[i].Port == port &&
                string.Equals(_ports[i].IpText, ipText, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    private static bool TryReadPortSpec(out string ipText, out uint address, out int port)
    {
        ipText = string.Empty;
        address = 0u;
        port = 0;

        if (_portEdit == IntPtr.Zero)
            return false;

        var sb = new StringBuilder(64);
        GetWindowTextW(_portEdit, sb, sb.Capacity);
        string spec = sb.ToString().Trim();

        int separator = spec.IndexOf(':');
        if (separator <= 0 || separator + 1 >= spec.Length)
            return false;

        string ip = spec[..separator].Trim();
        if (!ParseIpAddress(ip, out address) || !ParsePortNumber(spec[(separator + 1)..], out port))
            return false;

        ipText = ip;
        return true;
    }

    private static void AutoStartMonitoringIfConfigured()
    {
        if (_entries.Count > 0 || _ports.Count > 0)
            StartMonitoring(showEmptyWarning: false);
    }

    private static void StartMonitoring(bool showEmptyWarning = true)
    {
        if (_monitoring)
            return;

        if (_entries.Count == 0 && _ports.Count == 0)
        {
            if (showEmptyWarning)
            {
                MessageBoxW(_hwnd, "Add at least one executable or port before starting.", "Regurgit8's Process Watchdog", 0x00000030);
            }
            return;
        }

        int interval = ReadIntervalSeconds();
        _monitoring = true;
        SetTimer(_hwnd, TimerId, (uint)(interval * 1000), IntPtr.Zero);

        EnableWindow(_intervalEdit, false);
        EnableWindow(_portEdit, false);
        EnableWindow(_addButton, false);
        EnableWindow(_removeButton, false);
        EnableWindow(_addPortButton, false);
        EnableWindow(_removePortButton, false);
        EnableWindow(_setScriptButton, false);
        EnableWindow(_clearScriptButton, false);
        EnableWindow(_setPortScriptButton, false);
        EnableWindow(_startButton, false);
        EnableWindow(_stopButton, true);
        SetWindowTextW(_statusLabel, $"Monitoring ({interval}s interval)");
        Log("Monitoring started.");
        SaveConfig();

        OnWatchTick();
    }

    private static void StopMonitoring()
    {
        if (!_monitoring)
            return;

        _monitoring = false;
        KillTimer(_hwnd, TimerId);

        EnableWindow(_intervalEdit, true);
        EnableWindow(_portEdit, true);
        EnableWindow(_addButton, true);
        EnableWindow(_removeButton, true);
        EnableWindow(_addPortButton, true);
        EnableWindow(_removePortButton, true);
        EnableWindow(_setScriptButton, true);
        EnableWindow(_clearScriptButton, true);
        EnableWindow(_setPortScriptButton, true);
        EnableWindow(_startButton, true);
        EnableWindow(_stopButton, false);
        SetWindowTextW(_statusLabel, "Paused");
        Log("Monitoring paused.");
    }

    // One monitoring cycle. Every watched executable is enumerated again from
    // scratch on every cycle (fresh Process objects, fresh PIDs, fresh start
    // times) and every Process handle the enumeration opens is closed before
    // the cycle ends, so nothing stale survives from an earlier check and a
    // process that died between two ticks is always noticed on the next one.
    private static void OnWatchTick()
    {
        foreach (WatchEntry entry in _entries)
        {
            if (string.IsNullOrWhiteSpace(entry.ExePath))
                continue;

            string exeName = Path.GetFileName(entry.ExePath);
            List<RunningInstance> instances = EnumerateInstances(entry.ExePath);

            if (instances.Count == 0)
            {
                Log($"Not running  {exeName} | PID n/a | start time n/a | run time n/a");

                if (File.Exists(entry.ExePath))
                    Relaunch(entry);

                continue;
            }

            foreach (RunningInstance instance in instances)
            {
                Log($"Running  {exeName} | PID {instance.Pid} | " +
                    $"start time {FormatStartTime(instance.StartTime)} | " +
                    $"run time {FormatRunTime(instance.StartTime)}");
            }
        }

        // Ports get one non-blocking probe step per cycle, so the same tick that
        // re-enumerates the processes also advances every outstanding connect.
        ProbePorts();
    }

    // One step of the port probe per monitored port, driven only from OnWatchTick.
    // A synchronous connect is unusable here: measured on this box it returns in
    // 0 ms for an open port but stalls for 2s .. 21s on a closed one, which would
    // freeze the UI message loop for that long. So each cycle either issues a
    // non-blocking connect (which returns WSAEWOULDBLOCK immediately) or polls a
    // connect issued on an earlier cycle with recv: a socket that got connected
    // answers WSAEWOULDBLOCK (no data, but the connect won) a few tens of ms
    // later, while a port nobody listens on stays WSAENOTCONN and is declared
    // closed once PortProbeDeadlineMs passed without the connect winning.
    private static void ProbePorts()
    {
        if (_ports.Count == 0 || !EnsureWsaStartup())
            return;

        if (_probeBuffer == IntPtr.Zero)
            _probeBuffer = Marshal.AllocHGlobal(32);

        ulong now = GetTickCount64();
        for (int i = 0; i < _ports.Count; i++)
        {
            PortEntry entry = _ports[i];
            // -1 while the connect is still in flight: nothing is decided, so no
            // transition is logged and the trigger never fires twice.
            int open = ProbeStep(entry, now);
            if (open < 0)
                continue;

            // The very first decision is reported even when it says "closed",
            // so a watched-but-dead port is visible in the log right away.
            if ((entry.Open ? 1 : 0) != open || !entry.Settled)
            {
                entry.Open = open == 1;
                entry.Settled = true;
                RefreshPortItem(i);
                Log(entry.Open
                    ? $"Port {entry.IpText}:{entry.Port} is open."
                    : $"Port {entry.IpText}:{entry.Port} is closed.");
            }

            if (!entry.Open)
            {
                // The port going closed rearms the one-shot trigger.
                entry.Fired = false;
                continue;
            }

            if (entry.Fired)
                continue;

            entry.Fired = true;
            LaunchPortTrigger(entry);
        }
    }

    // 1 = open, 0 = closed, -1 = probe issued but not settled yet. Every socket
    // this call opens is closed before it returns, except the one whose connect
    // is deliberately kept alive until the next cycle's poll.
    private static int ProbeStep(PortEntry entry, ulong now)
    {
        if (entry.ProbeSocket == 0)
            return IssueProbe(entry, now);

        nint sock = entry.ProbeSocket;
        int rc = recv(sock, _probeBuffer, 16, 0);
        int failed = WSAGetLastError();
        if (rc >= 0 || failed == WsaWouldBlock)
        {
            // Connected: the connect won, there is simply nothing to receive.
            closesocket(sock);
            entry.ProbeSocket = 0;
            return 1;
        }

        if (failed == WsaNotYetConnected && now - entry.ProbeSince < PortProbeDeadlineMs)
            return -1;   // still in flight, polled again on the next cycle

        closesocket(sock);
        entry.ProbeSocket = 0;
        return 0;
    }

    private static int IssueProbe(PortEntry entry, ulong now)
    {
        nint sock = socket(2, 0, 0);
        if (sock == InvalidSocket)
            return entry.Open ? 1 : 0;   // could not even make a socket: keep the last state

        // Non-blocking from the start, so the connect never waits for the port.
        Marshal.WriteInt32(_ioctlBuffer, 0, 1);
        ioctlsocket(sock, FionbIo, _ioctlBuffer);

        // sockaddr_in is network byte order throughout, and the fields are written
        // little-endian, so both numbers are stored byte-reversed: the port
        // 0x711E goes down as 71 1E and the address as dot-ordered octets.
        var sa = new SockAddrInW
        {
            family = 2,
            port = (ushort)((entry.Port << 8) | (entry.Port >> 8)),
            addr = (entry.Address << 24) | ((entry.Address & 0xFF00) << 8) |
                ((entry.Address >> 8) & 0xFF00) | (entry.Address >> 24),
            zero = 0
        };

        // sizeof(sockaddr_in) is always 16 bytes.
        int rc = connect(sock, ref sa, 16);
        int failed = WSAGetLastError();
        if (rc == 0)
        {
            closesocket(sock);
            return 1;
        }

        if (rc < 0 && failed == WsaWouldBlock)
        {
            entry.ProbeSocket = sock;
            entry.ProbeSince = now;
            return -1;   // settled by a later poll
        }

        closesocket(sock);
        return 0;
    }

    // The trigger always runs here, on the box this process is running on: a port
    // opening on another LAN machine only decides WHEN the local script starts.
    private static void LaunchPortTrigger(PortEntry entry)
    {
        string script = entry.TriggerScript;
        if (string.IsNullOrWhiteSpace(script))
        {
            Log($"Port {entry.IpText}:{entry.Port} is open but has no trigger script configured.");
            return;
        }

        if (!File.Exists(script))
        {
            Log($"Trigger script missing for port {entry.IpText}:{entry.Port}: {script}");
            return;
        }

        try
        {
            using (Process.Start(new ProcessStartInfo
            {
                FileName = script,
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(script) ?? AppContext.BaseDirectory
            }))
            {
                // The started process only needs to be created; closing the handle
                // right away keeps long-running sessions from accumulating one
                // open handle per trigger (same reasoning as Relaunch).
            }

            Log($"Port {entry.IpText}:{entry.Port} opened: started {Path.GetFileName(script)}");
        }
        catch (Exception ex)
        {
            Log($"Failed to start trigger for port {entry.IpText}:{entry.Port}: {ex.Message}");
        }
    }

    // Fresh enumeration of one watched executable for the current cycle only.
    // GetProcessesByName is called on every cycle and the returned Process
    // objects are always disposed at the end of that same cycle, so no handle,
    // PID or query result is ever reused from a previous check.
    private static List<RunningInstance> EnumerateInstances(string exePath)
    {
        var found = new List<RunningInstance>();

        string target;
        try
        {
            target = Path.GetFullPath(exePath);
        }
        catch (Exception)
        {
            // Unusable path: nothing can match it, but the cycle continues.
            return found;
        }

        string processName = Path.GetFileNameWithoutExtension(target);
        Process[] processes = Process.GetProcessesByName(processName);

        try
        {
            foreach (Process process in processes)
            {
                try
                {
                    if (process.HasExited)
                        continue;

                    string? runningPath = process.MainModule?.FileName;
                    if (runningPath == null ||
                        !string.Equals(Path.GetFullPath(runningPath), target, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;   // same name, different program
                    }

                    int pid = process.Id;
                    DateTime? startTime = null;
                    try
                    {
                        startTime = process.StartTime;
                    }
                    catch (InvalidOperationException) { }                       // exited between the checks
                    catch (System.ComponentModel.Win32Exception) { }            // access denied

                    found.Add(new RunningInstance(pid, startTime));
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
                catch (Exception)
                {
                    // One unreadable process must never abort the whole cycle.
                }
            }
        }
        finally
        {
            foreach (Process process in processes)
                process.Dispose();
        }

        return found;
    }

    private static string FormatStartTime(DateTime? startTime)
    {
        return startTime?.ToString("yyyy-MM-dd HH:mm:ss") ?? "n/a";
    }

    private static string FormatRunTime(DateTime? startTime)
    {
        if (startTime is null)
            return "n/a";

        TimeSpan runTime = DateTime.Now - startTime.Value;
        if (runTime < TimeSpan.Zero)
            runTime = TimeSpan.Zero;

        // "hh:mm:ss" wraps at 24 hours, so show days explicitly for longer runs.
        return runTime.TotalDays >= 1
            ? $"{(int)runTime.TotalDays}d {runTime:hh\\:mm\\:ss}"
            : runTime.ToString(@"hh\:mm\:ss");
    }

    private static void Relaunch(WatchEntry entry)
    {
        string launchPath = entry.ExePath;
        bool usingScript = !string.IsNullOrWhiteSpace(entry.LaunchScript);
        if (usingScript)
        {
            if (!File.Exists(entry.LaunchScript))
            {
                Log($"Launch script missing for {Path.GetFileName(entry.ExePath)}: {entry.LaunchScript}");
                return;
            }

            launchPath = entry.LaunchScript!;
        }

        try
        {
            using (Process.Start(new ProcessStartInfo
            {
                FileName = launchPath,
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(launchPath) ?? AppContext.BaseDirectory
            }))
            {
                // The started process only needs to be created; closing the
                // handle right away keeps long-running sessions from
                // accumulating one open handle per relaunch.
            }

            Log(usingScript
                ? $"Relaunched {Path.GetFileName(entry.ExePath)} via {Path.GetFileName(launchPath)}"
                : $"Relaunched: {Path.GetFileName(entry.ExePath)}");
        }
        catch (Exception ex)
        {
            Log($"Failed to relaunch {Path.GetFileName(entry.ExePath)}: {ex.Message}");
        }
    }

    private static void StartHeartbeatPump()
    {
        // The heartbeat is driven by a thread-pool timer that posts a high-priority WM_APP
        // message to the UI thread's message loop — the same loop that already handles all
        // user input — instead of a SetTimer/WM_TIMER window timer (WM_TIMER is a
        // low-priority, best-effort message that can be delayed or dropped entirely).
        // The configured period is re-read live on every tick, so changing
        // "Verify running every" takes effect at the next sweep.
        _heartbeatTimer?.Dispose();
        _heartbeatTimer = new System.Threading.Timer(
            HeartbeatSweep,
            null,
            TimeSpan.FromSeconds(HeartbeatSweepSeconds),
            TimeSpan.FromSeconds(HeartbeatSweepSeconds));
    }

    private static void HeartbeatSweep(object? state)
    {
        if (_hwnd != IntPtr.Zero)
            PostMessageW(_hwnd, (uint)WmApp, 0, IntPtr.Zero);
    }

    private static void OnHeartbeatTick()
    {
        int minutes = ReadHeartbeatMinutes();
        if ((DateTime.Now - _lastHeartbeat).TotalMinutes < minutes)
            return;

        _lastHeartbeat = DateTime.Now;
        Log("Heartbeat: Regurgit8's Process Watchdog is still running.");
    }

    private static void Log(string message, bool toFile = true)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}";
        ListInsertString(_logList, 0, line);
        int count = (int)SendMessageW(_logList, LbGetcount, IntPtr.Zero, IntPtr.Zero);
        if (count > 200)
            SendMessageW(_logList, LbDeletestring, (nint)(count - 1), IntPtr.Zero);

        if (toFile)
            WriteLogFile(line);
    }

    private static void WriteLogFile(string line)
    {
        if (_logFileCheck == IntPtr.Zero || !IsLogFileEnabled())
            return;

        try
        {
            File.AppendAllText(_logPath, line + Environment.NewLine);
        }
        catch
        {
            // Non-fatal for the current session.
        }
    }

    private static bool IsLogFileEnabled()
    {
        if (_logFileCheck == IntPtr.Zero)
            return false;

        return (int)SendMessageW(_logFileCheck, BmGetcheck, IntPtr.Zero, IntPtr.Zero) != 0;
    }

    private static void ListAddString(nint list, string text)
    {
        nint textPtr = Marshal.StringToHGlobalUni(text);
        try
        {
            SendMessageW(list, LbAddstring, IntPtr.Zero, textPtr);
        }
        finally
        {
            Marshal.FreeHGlobal(textPtr);
        }
    }

    private static void ListInsertString(nint list, int index, string text)
    {
        nint textPtr = Marshal.StringToHGlobalUni(text);
        try
        {
            SendMessageW(list, LbInsertstring, (nint)index, textPtr);
        }
        finally
        {
            Marshal.FreeHGlobal(textPtr);
        }
    }

    private static int ReadIntervalSeconds()
    {
        var sb = new StringBuilder(16);
        GetWindowTextW(_intervalEdit, sb, sb.Capacity);
        return int.TryParse(sb.ToString(), out int value) && value is >= 1 and <= 3600
            ? value
            : DefaultIntervalSeconds;
    }

    private static int ReadHeartbeatMinutes()
    {
        var sb = new StringBuilder(16);
        GetWindowTextW(_heartbeatEdit, sb, sb.Capacity);
        return int.TryParse(sb.ToString(), out int value) && value is >= 1 and <= MaxHeartbeatMinutes
            ? value
            : DefaultHeartbeatMinutes;
    }

    private static void LoadConfig()
    {
        if (!File.Exists(_configPath))
            return;

        try
        {
            foreach (string rawLine in File.ReadAllLines(_configPath))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith('#'))
                    continue;

                if (line.StartsWith("interval=", StringComparison.OrdinalIgnoreCase))
                {
                    string value = line["interval=".Length..].Trim();
                    if (int.TryParse(value, out int seconds) && seconds is >= 1 and <= 3600)
                        SetWindowTextW(_intervalEdit, seconds.ToString());
                    continue;
                }

                if (line.StartsWith("logfile=", StringComparison.OrdinalIgnoreCase))
                {
                    string value = line["logfile=".Length..].Trim();
                    bool enabled = !bool.TryParse(value, out bool parsed) || parsed;
                    SendMessageW(_logFileCheck, BmSetcheck, (nint)(enabled ? 1 : 0), IntPtr.Zero);
                    continue;
                }

                if (line.StartsWith("heartbeat=", StringComparison.OrdinalIgnoreCase))
                {
                    string value = line["heartbeat=".Length..].Trim();
                    if (int.TryParse(value, out int minutes) && minutes is >= 1 and <= MaxHeartbeatMinutes)
                        SetWindowTextW(_heartbeatEdit, minutes.ToString());
                    continue;
                }

                if (line.StartsWith("tray=", StringComparison.OrdinalIgnoreCase))
                {
                    string value = line["tray=".Length..].Trim();
                    bool enabled = bool.TryParse(value, out bool trayParsed) && trayParsed;
                    SendMessageW(_trayCheck, BmSetcheck, (nint)(enabled ? 1 : 0), IntPtr.Zero);
                    EnableWindow(_trayMinimizeCheck, enabled);
                    continue;
                }

                if (line.StartsWith("trayminimize=", StringComparison.OrdinalIgnoreCase))
                {
                    string value = line["trayminimize=".Length..].Trim();
                    bool enabled = bool.TryParse(value, out bool minParsed) && minParsed;
                    SendMessageW(_trayMinimizeCheck, BmSetcheck, (nint)(enabled ? 1 : 0), IntPtr.Zero);
                    continue;
                }

                if (line.StartsWith("port=", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryParsePortLine(line["port=".Length..], out string ipText, out uint address, out int port, out string? triggerScript))
                    {
                        PortEntry monitored = new PortEntry(ipText, address, port);
                        monitored.TriggerScript = triggerScript;
                        _ports.Add(monitored);
                        ListAddString(_portList, FormatPortEntry(monitored));
                    }
                    continue;
                }

                if (TryParseWatchLine(line, out WatchEntry entry))
                {
                    _entries.Add(entry);
                    ListAddString(_exeList, FormatEntry(entry));
                }
            }
        }
        catch
        {
            Log("Could not load saved settings.");
        }
    }

    private static void SaveConfig()
    {
        try
        {
            var lines = new List<string>
            {
                $"interval={ReadIntervalSeconds()}",
                $"logfile={(IsLogFileEnabled() ? "true" : "false")}",
                $"heartbeat={ReadHeartbeatMinutes()}",
                $"tray={(IsTrayEnabled() ? "true" : "false")}",
                $"trayminimize={(IsMinimizeToTrayEnabled() ? "true" : "false")}"
            };
            foreach (WatchEntry entry in _entries)
            {
                if (string.IsNullOrWhiteSpace(entry.ExePath))
                    continue;

                lines.Add(string.IsNullOrWhiteSpace(entry.LaunchScript)
                    ? entry.ExePath
                    : $"{entry.ExePath}|{entry.LaunchScript}");
            }
            foreach (PortEntry port in _ports)
            {
                lines.Add(string.IsNullOrWhiteSpace(port.TriggerScript)
                    ? $"port={port.IpText}|{port.Port}"
                    : $"port={port.IpText}|{port.Port}|{port.TriggerScript}");
            }

            File.WriteAllLines(_configPath, lines);
        }
        catch
        {
            // Non-fatal for the current session.
        }
    }

    // A monitored port: port=10.20.30.40|8080 or port=10.20.30.40|8080|E:\start.bat
    private static bool TryParsePortLine(string line, out string ipText, out uint address, out int port, out string? triggerScript)
    {
        ipText = string.Empty;
        address = 0u;
        port = 0;
        triggerScript = null;

        string[] parts = line.Split('|');
        if (parts.Length is < 2 or > 3)
            return false;

        if (!ParseIpAddress(parts[0].Trim(), out address) || !ParsePortNumber(parts[1].Trim(), out port))
            return false;

        ipText = parts[0].Trim();
        if (parts.Length == 3 && parts[2].Trim().Length > 0)
            triggerScript = parts[2].Trim();
        return true;
    }

    private static bool TryParseWatchLine(string line, out WatchEntry entry)
    {
        entry = new WatchEntry();
        int separator = line.IndexOf('|');
        if (separator < 0)
        {
            entry.ExePath = line;
            return true;
        }

        string exe = line[..separator].Trim();
        string script = line[(separator + 1)..].Trim();
        if (exe.Length == 0)
            return false;

        entry.ExePath = exe;
        entry.LaunchScript = script.Length == 0 ? null : script;
        return true;
    }

    private static bool TryPickFile(out string path, string title, params string[] filterParts)
    {
        path = string.Empty;

        const int maxChars = 32768;
        nint filterPtr = IntPtr.Zero;
        nint titlePtr = IntPtr.Zero;
        nint filePtr = IntPtr.Zero;

        try
        {
            filterPtr = AllocFilterW(filterParts);
            titlePtr = Marshal.StringToHGlobalUni(title);
            filePtr = Marshal.AllocHGlobal(maxChars * 2);
            Marshal.WriteInt16(filePtr, 0);

            var ofn = new OpenFileNameW
            {
                lStructSize = Marshal.SizeOf<OpenFileNameW>(),
                hwndOwner = _hwnd,
                lpstrFilter = filterPtr,
                nFilterIndex = 1,
                lpstrFile = filePtr,
                nMaxFile = maxChars,
                lpstrTitle = titlePtr,
                Flags = (int)(OfnExplorer | OfnPathmustexist | OfnFilemustexist | OfnNochangedir | OfnEnableSizing)
            };

            if (!GetOpenFileNameW(ref ofn))
                return false;

            string? selected = Marshal.PtrToStringUni(filePtr);
            if (string.IsNullOrWhiteSpace(selected))
                return false;

            path = Path.GetFullPath(selected);
            return File.Exists(path);
        }
        finally
        {
            if (titlePtr != IntPtr.Zero)
                Marshal.FreeHGlobal(titlePtr);
            if (filePtr != IntPtr.Zero)
                Marshal.FreeHGlobal(filePtr);
            if (filterPtr != IntPtr.Zero)
                Marshal.FreeCoTaskMem(filterPtr);
        }
    }

    private static nint AllocFilterW(params string[] parts)
    {
        int charCount = 0;
        foreach (string part in parts)
            charCount += part.Length + 1;
        charCount += 1;

        nint ptr = Marshal.AllocCoTaskMem(charCount * 2);
        int offset = 0;
        foreach (string part in parts)
        {
            foreach (char c in part)
            {
                Marshal.WriteInt16(ptr, offset, c);
                offset += 2;
            }

            Marshal.WriteInt16(ptr, offset, 0);
            offset += 2;
        }

        Marshal.WriteInt16(ptr, offset, 0);
        return ptr;
    }

    private static void SetMinimumWindowSize(nint lParam, int minWidth, int minHeight)
    {
        var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        info.ptMinTrackSize.x = minWidth;
        info.ptMinTrackSize.y = minHeight;
        Marshal.StructureToPtr(info, lParam, false);
    }

    private delegate nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassW
    {
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public nint lpszMenuName;
        public string lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint hwnd;
        public uint message;
        public nuint wParam;
        public nint lParam;
        public uint time;
        public int pt_x;
        public int pt_y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenFileNameW
    {
        public int lStructSize;
        public nint hwndOwner;
        public nint hInstance;
        public nint lpstrFilter;
        public nint lpstrCustomFilter;
        public int nMaxCustFilter;
        public int nFilterIndex;
        public nint lpstrFile;
        public int nMaxFile;
        public nint lpstrFileTitle;
        public int nMaxFileTitle;
        public nint lpstrInitialDir;
        public nint lpstrTitle;
        public int Flags;
        public ushort nFileOffset;
        public ushort nFileExtension;
        public nint lpstrDefExt;
        public nint lCustData;
        public nint lpfnHook;
        public nint lpTemplateName;
        public nint pvReserved;
        public int dwReserved;
        public int FlagsEx;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public Point ptReserved;
        public Point ptMaxSize;
        public Point ptMaxPosition;
        public Point ptMinTrackSize;
        public Point ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    // PAINTSTRUCT (user32). validDpa must be present: on x64 omitting it leaves
    // 4 bytes short and BeginPaint/EndPaint overrun the managed buffer.
    [StructLayout(LayoutKind.Sequential)]
    private struct PaintStruct
    {
        public nint hdc;
        public int fErase;
        public Rect rcPaint;
        public int fRestore;
        public int fIncUpdate;
        public int validDpa;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] rgbReserved;
    }

    // The classic (pre-NOTIFYICON_VERSION_4) layout is all we need: add/remove
    // the icon, set the tooltip, and receive a uCallbackMessage. Keeping the
    // struct minimal keeps cbSize/Marshal.SizeOf valid — Shell_NotifyIconW
    // rejects a mismatched size, and the size of the trailing version-4 fields
    // varies by Windows build, so we deliberately stop before them.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTooltip;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassW(ref WndClassW lpWndClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(
        int dwExStyle, string lpClassName, string lpWindowName, int dwStyle,
        int x, int y, int nWidth, int nHeight, nint hWndParent, nint hMenu,
        nint hInstance, nint lpParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool UpdateWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool EnableWindow(nint hWnd, bool enable);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint DefWindowProcW(nint hWnd, uint msg, nuint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool GetMessageW(out Msg lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessageW(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(nint hWnd, uint msg, nuint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SetWindowTextW(nint hWnd, string text);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(nint hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern nint SetTimer(nint hWnd, nint nIDEvent, uint uElapse, nint lpTimerFunc);

    [DllImport("user32.dll")]
    private static extern bool KillTimer(nint hWnd, nint uIDEvent);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(nint hWnd, string text, string caption, uint type);

    [DllImport("user32.dll")]
    private static extern nint LoadCursor(nint hInstance, int lpCursorName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint CreateIconFromResourceEx(
        nint presbits, uint dwResSize, bool fIcon, uint dwVersion,
        int cxDesired, int cyDesired, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint hIcon);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? lpModuleName);

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(nint pvReserved, uint dwCoInit);

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetOpenFileNameW(ref OpenFileNameW ofn);

    // --- System tray ---------------------------------------------------------

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIconW(int dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll")]
    private static extern nint CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(nint hMenu, uint uFlags, nint uIDNewItem, string lpNewItem);

    [DllImport("user32.dll")]
    private static extern bool EnableMenuItem(nint hMenu, uint uIDEnableItem, uint uFlags);

    [DllImport("user32.dll")]
    private static extern nint TrackPopupMenu(nint hMenu, uint uFlags, int x, int y, int nReserved, nint hWnd, nint prcRect);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point lpPoint);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(nint hMenu);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hWnd);

    [DllImport("gdi32.dll")]
    private static extern nint CreateSolidBrush(uint crColor);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint hObject);

    [DllImport("gdi32.dll")]
    private static extern uint SetTextColor(nint hdc, uint crColor);

    [DllImport("gdi32.dll")]
    private static extern uint SetBkColor(nint hdc, uint crColor);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hWnd, nint hDC);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint hWnd, out Rect lpRect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint hWnd, ref Point lpPoint);

    [DllImport("user32.dll")]
    private static extern bool BeginPaint(nint hWnd, out PaintStruct lpPaint);

    [DllImport("user32.dll")]
    private static extern bool EndPaint(nint hWnd, ref PaintStruct lpPaint);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int DrawTextW(nint hdc, string lpString, int nCount, ref Rect lprc, uint format);

    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(nint hdc, int xLeft, int yTop, int cxWidth, int cyWidth,
        nint hIcon, nint hRes, uint dwStepDelay, uint dwFlags);

    // GDI1 SetPixel: draws one pixel directly into a DC. The embedded 48x48 icon
    // is rendered into its own 96x96 off-screen bitmap with these calls (once per
    // popup) because CreateIconFromResourceEx/DrawIconEx cannot render the
    // PNG-encoded frames of icon.ico.
    [DllImport("gdi32.dll")]
    private static extern nint SetPixel(nint hdc, int x, int y, uint color);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint hdc, nint hObject);

    [DllImport("gdi32.dll")]
    private static extern int SetBkMode(nint hdc, int iBkMode);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateFontW(int nHeight, int nWidth, int nEscapement, int nOrientation,
        int nWeight, int bItalic, int bUnderline, int bStrikeOut, int iCharSet, int iOutPrec,
        int iClipPrec, int iQuality, int iPitchAndFamily, string lpszFace);

    [DllImport("gdi32.dll")]
    private static extern nint GetStockObject(int fnIndex);

    // WM_SETFOCUS handler for the About popup: gives the popup keyboard focus so
    // WM_KEYDOWN messages arrive in its own wndproc.
    [DllImport("user32.dll")]
    private static extern int SetFocus(nint hWnd);

    // Mouse capture so a selection drag keeps tracking the pointer outside the
    // About box until the button is released.
    [DllImport("user32.dll")]
    private static extern nint SetCapture(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    // Grows a client rect to the full window rect (title bar + frame) for the
    // About box, whose painted square is the client area.
    [DllImport("user32.dll")]
    private static extern bool AdjustWindowRectEx(ref Rect lpRect, int dwStyle, bool bMenu, int dwExStyle);

    // Clipboard plumbing for the About box's Ctrl+C.
    [DllImport("user32.dll")]
    private static extern bool OpenClipboard(nint hWndNewOwner);

    [DllImport("user32.dll")]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll")]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll")]
    private static extern nint SetClipboardData(uint uFormat, nint hMem);

    [DllImport("kernel32.dll")]
    private static extern nint GlobalAlloc(uint uFlags, nuint dwBytes);

    [DllImport("kernel32.dll")]
    private static extern nint GlobalLock(nint hMem);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalUnlock(nint hMem);

    [DllImport("kernel32.dll")]
    private static extern nint GlobalFree(nint hMem);

    // Full-window repaint request (lpRect = NULL invalidates the whole client
    // area). InvalidateRect lives in user32.dll, NOT gdi32.dll: importing it
    // from the wrong module makes every call throw EntryPointNotFoundException
    // inside the wndproc, which terminates the process. The Rect overload lets
    // the caret blink invalidate only its own column.
    [DllImport("user32.dll")]
    private static extern int InvalidateRect(nint hWnd, nint lpRect, int fErase);

    [DllImport("user32.dll", EntryPoint = "InvalidateRect")]
    private static extern int InvalidateRectRect(nint hWnd, ref Rect lpRect, int fErase);

    // Fills a rectangle with a brush. FillRect is exported by user32.dll, not
    // gdi32.dll (the earlier note claiming it does not exist was wrong).
    [DllImport("user32.dll")]
    private static extern int FillRect(nint hdc, ref Rect lprc, nint hbr);

    // Off-screen composition for the About popup: a memory DC + bitmap the box
    // is rendered into, blitted to the window with BitBlt.
    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint hdc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleBitmap(nint hdc, int cx, int cy);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(nint hdc, int x, int y, int cx, int cy,
        nint hdcSrc, int x1, int y1, uint rop);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint hdc);

    // I-beam feedback over the selectable text.
    [DllImport("user32.dll")]
    private static extern nint SetCursor(nint hCursor);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(nint hWnd, ref Point lpPoint);

    // Winsock (System32's own winsock stack). Winsock 1.1's BSD-style API is the
    // part that binds cleanly from C#: socket/connect/closesocket/ioctlsocket are
    // real name exports of ws2_32.dll, and the modern overlapped ConnectEx route
    // is not reachable from [DllImport] because its entry point is handed out as
    // a function pointer by WSAIoctl, which C# cannot invoke.
    [DllImport("ws2_32.dll", CharSet = CharSet.Unicode)]
    private static extern int WSAStartup(int wVersionRequested, nint lpWSAData);

    [DllImport("ws2_32.dll", CharSet = CharSet.Unicode)]
    private static extern nint socket(int af, int type, int protocol);

    [DllImport("ws2_32.dll", CharSet = CharSet.Unicode)]
    private static extern nint WSASocketW(int af, int type, int protocol, nint lpProtocolInfo, int g, uint dwFlags);

    [DllImport("ws2_32.dll", CharSet = CharSet.Unicode)]
    private static extern int connect(nint s, ref SockAddrInW name, int namelen);

    // recv is what settles a connect that was issued non-blocking: on a socket
    // that got connected it fails with WSAEWOULDBLOCK (there is nothing to read),
    // while a socket whose connect has not won yet fails with WSAENOTCONN.
    [DllImport("ws2_32.dll", CharSet = CharSet.Unicode)]
    private static extern int recv(nint s, nint buf, int len, uint flags);

    [DllImport("ws2_32.dll", CharSet = CharSet.Unicode)]
    private static extern int closesocket(nint s);

    [DllImport("ws2_32.dll", CharSet = CharSet.Unicode)]
    private static extern int ioctlsocket(nint s, uint cmd, nint ptr);

    [DllImport("ws2_32.dll", CharSet = CharSet.Unicode)]
    private static extern int WSAGetLastError();

    [DllImport("kernel32.dll")]
    private static extern ulong GetTickCount64();

    [StructLayout(LayoutKind.Sequential)]
    private struct SockAddrInW
    {
        public ushort family;          // AF_INET = 2
        public ushort port;            // network byte order
        public uint addr;              // IPv4 in network byte order (S_un.S_addr)
        public nint zero;              // sin_zero[8]
    }

    // INVALID_SOCKET: (SOCKET)(~0). Socket handles are pointer-sized in winsock2.
    private static nint InvalidSocket = (nint)4294967295u;

    // Winsock error numbers (WSABASEERR + errno). Only the ones that decide a
    // port's state are named here.
    private const int WsaWouldBlock = 10035;        // WSAEWOULDBLOCK: connect pending / socket connected with no data
    private const int WsaNotYetConnected = 10057;   // WSAENOTCONN: the connect has not won yet
    private const int PortProbeDeadlineMs = 2000;   // a connect that has not won by now means a closed port

    // FIONBIO: IOC_IN | 'F' | 'I' << 8 | 'O' << 16, masked by IOCPARM_MASK.
    private const uint FionbIo = 0x8004667Eu;

    // Winsock has to be initialised once before any of its calls, and it wants a
    // real WSADATA buffer (NULL makes it fail with WSAEFAULT).
    private static bool _wsaReady;
    private static nint _wsaData;
    private static nint _ioctlBuffer;   // the LONG FIONBIO reads its argument from
    private static nint _probeBuffer;   // receive buffer for the connect poll

    private static bool EnsureWsaStartup()
    {
        if (_wsaReady)
            return true;

        if (_wsaData == IntPtr.Zero)
            _wsaData = Marshal.AllocHGlobal(144);
        if (_ioctlBuffer == IntPtr.Zero)
            _ioctlBuffer = Marshal.AllocHGlobal(8);
        if (_probeBuffer == IntPtr.Zero)
            _probeBuffer = Marshal.AllocHGlobal(32);

        _wsaReady = WSAStartup(0x0202, _wsaData) == 0;
        return _wsaReady;
    }

    // "10.20.30.40" -> the four octets as one number, 0x0A141E28. IssueProbe
    // byte-reverses it because sockaddr_in keeps S_un.S_addr in network byte
    // order.
    private static bool ParseIpAddress(string text, out uint address)
    {
        uint parts = 0u;
        int seen = 0;
        foreach (string piece in text.Split('.'))
        {
            if (!int.TryParse(piece, out int value) || value < 0 || value > 255)
            {
                address = 0u;
                return false;
            }
            parts = (parts << 8) | (uint)value;
            seen += 1;
        }
        if (seen != 4)
        {
            address = 0u;
            return false;
        }
        address = parts;
        return true;
    }

    private static bool ParsePortNumber(string text, out int port)
    {
        if (!int.TryParse(text, out port) || port < 1 || port > 65535)
        {
            port = 0;
            return false;
        }

        return true;
    }
}
