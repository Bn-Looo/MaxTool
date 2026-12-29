(() => {
  'use strict';

  const post = (msg) => {
    try {
      if (window.chrome && window.chrome.webview) {
        window.chrome.webview.postMessage(msg);
      }
    } catch (_) {}
  };

  // 「进程」页 18 个可选列（默认列总宽与 1240×750 窗口精确契合，零横向挤压与抖动）
  const procColDefs = [
    { key: 'type', label: '类型', def: true, w: 88 },
    { key: 'status', label: '状态', def: true, w: 78, center: true },
    { key: 'publisher', label: '发布者', def: false, w: 132 },
    { key: 'pid', label: 'PID', def: false, w: 66, num: true },
    { key: 'exeName', label: '进程名称', def: false, w: 145 },
    { key: 'path', label: '命令行/路径', def: false, w: 220 },
    { key: 'cpuPercent', label: 'CPU', def: true, metric: true, num: true, w: 76 },
    { key: 'memoryMb', label: '内存', def: true, metric: true, num: true, w: 88 },
    { key: 'diskMbPerSec', label: '磁盘', def: true, metric: true, num: true, w: 92 },
    { key: 'netMbps', label: '网络', def: false, metric: true, num: true, w: 86 },
    { key: 'gpuPercent', label: 'GPU', def: true, metric: true, num: true, w: 76 },
    { key: 'vramMb', label: '显存', def: true, metric: true, num: true, w: 84 },
    { key: 'gpuEngine', label: 'GPU 引擎', def: false, w: 112 },
    { key: 'npuPercent', label: 'NPU', def: false, metric: true, num: true, w: 74 },
    { key: 'powerUsage', label: '电源使用情况', def: true, w: 92 },
    { key: 'handles', label: '句柄', def: false, num: true, w: 72 },
    { key: 'threads', label: '线程', def: false, num: true, w: 64 },
    { key: 'arch', label: '架构', def: false, w: 58 }
  ];

  const detailColDefs = [
    { key: 'pid', label: 'PID', def: true, num: true },
    { key: 'stateText', label: '状态', def: true },
    { key: 'user', label: '用户名', def: true },
    { key: 'sessionId', label: '会话 ID', def: false, num: true },
    { key: 'cpuInt', label: 'CPU', def: true, num: true },
    { key: 'cpuTime', label: 'CPU 时间', def: false },
    { key: 'workingSetKb', label: '工作集', def: false, num: true },
    { key: 'memActiveKb', label: '专用内存', def: true, num: true },
    { key: 'privateCommitKb', label: '提交大小', def: false, num: true },
    { key: 'gpuPct', label: 'GPU', def: false, num: true },
    { key: 'gpuEngine', label: 'GPU 引擎', def: false },
    { key: 'vramDed', label: '专用 GPU 内存', def: false, num: true },
    { key: 'vramShared', label: '共享 GPU 内存', def: false, num: true },
    { key: 'basePriority', label: '基本优先级', def: false, num: true },
    { key: 'handles', label: '句柄', def: true, num: true },
    { key: 'threads', label: '线程', def: false, num: true },
    { key: 'ioReadOps', label: 'I/O 读取', def: false, num: true },
    { key: 'ioWriteOps', label: 'I/O 写入', def: true, num: true },
    { key: 'ioOtherOps', label: 'I/O 其他', def: false, num: true },
    { key: 'ioReadBytes', label: 'I/O 读取字节', def: false, num: true },
    { key: 'ioWriteBytes', label: 'I/O 写入字节', def: false, num: true },
    { key: 'ioOtherBytes', label: 'I/O 其他字节', def: false, num: true },
    { key: 'path', label: '路径名称', def: false },
    { key: 'arch', label: '体系结构', def: true },
    { key: 'publisher', label: '发布者', def: false },
    { key: 'powerThrottle', label: '电源节流', def: false },
    { key: 'description', label: '描述', def: true },
    { key: 'rule', label: '调度规则', def: true }
  ];

  const startupColDefs = [
    { key: 'publisher', label: '发布者', def: true, w: 150 },
    { key: 'enabled', label: '状态', def: true, w: 84, center: true },
    { key: 'impactRank', label: '启动影响', def: true, w: 90, center: true },
    { key: 'tip', label: '说明', def: true, w: 260 }
  ];

  const state = {
    page: 'processes',
    perfTab: 'cpu',
    cpuView: 'grid',
    showCoreLabels: false,
    showCorePercent: false,
    sidebarCollapsed: false,
    filter: 'all',
    procCols: procColDefs.filter(c => c.def).map(c => c.key),
    detailCols: detailColDefs.filter(c => c.def).map(c => c.key),
    startupCols: startupColDefs.filter(c => c.def).map(c => c.key),
    procColWidths: {},
    detailColWidths: {},
    startupColWidths: {},
    perfNavWidth: 240,
    colInteracting: false,
    ctrlHeld: false,
    pointerDown: false,
    pendingSnapRender: false,
    deferUntil: 0,
    _perfNavSig: '',
    _perfDetailSig: '',
    _procHeadSig: '',
    _detailHeadSig: '',
    _startupHeadSig: '',
    suppressSortUntil: 0,
    groupByType: false,
    collapsedTypes: {},
    summaryMode: false,
    gpuView: 'engines',
    gpuEngineHistory: {},
    diskRateHistory: {},
    _rulesSig: '',
    _settingsInitialized: false,
    affTargetPid: null,
    affSelectedPrio: 'normal',
    valueMode: 'value',
    sortKey: 'memoryMb',
    sortDir: 'desc',
    detailSortKey: 'memoryMb',
    detailSortDir: 'desc',
    startupSortKey: 'impactRank',
    startupSortDir: 'desc',
    selectedPid: null,
    selectedStartupId: null,
    focusedRuleExe: null,
    expanded: {},
    paused: false,
    pauseGen: 0,
    lastHostGen: -1,
    tickSeq: 0,
    hostAppearance: { theme: 'aurora', style: 'default', isLight: false, language: 'zh-CN' },
    settings: { alwaysOnTop: false, followMaxToolTheme: true, theme: 'follow', refreshMs: 1000, replaceSystemTaskMgr: false },
    snap: null,
    startupItems: [],
    rules: [],
    coreHistory: [],
    contextDetailCol: null
  };

  const $ = (id) => document.getElementById(id);
  const esc = (s) => String(s ?? '').replace(/[&<>"']/g, m => ({ '&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;' }[m]));
  const fmtMem = (mb) => mb >= 1024 ? (mb / 1024).toFixed(1) + ' GB' : Math.round(mb || 0) + ' MB';
  const fmtBytes = (b) => b >= 1048576 ? (b / 1048576).toFixed(1) + ' MB' : (b >= 1024 ? Math.round(b / 1024) + ' KB' : (b || 0) + ' B');
  const fmtNetRate = (mbps) => {
    const v = Math.max(0, Number(mbps) || 0);
    if (v < 1) {
      const kbps = v * 1000;
      return kbps >= 100 ? `${Math.round(kbps)} Kbps` : `${kbps.toFixed(1)} Kbps`;
    }
    return v >= 1000 ? `${(v / 1000).toFixed(2)} Gbps` : `${v.toFixed(1)} Mbps`;
  };
  const fmtDiskSpeed = (mbPerSec) => {
    const v = Math.max(0, Number(mbPerSec) || 0);
    if (v < 1) {
      const kbs = v * 1024;
      return kbs >= 100 ? `${Math.round(kbs)} KB/秒` : `${kbs.toFixed(1)} KB/秒`;
    }
    return `${v.toFixed(1)} MB/秒`;
  };
  const fmtCapacity = (gb) => {
    const v = Math.max(0, Number(gb) || 0);
    if (v <= 0) return '--';
    return v >= 1024 ? `${(v / 1024).toFixed(1)} TB` : `${Math.round(v)} GB`;
  };
  const niceCeil = (peak, minScale = 1) => {
    const p = Math.max(minScale, Number(peak) || 0);
    const pow = Math.pow(10, Math.floor(Math.log10(p)));
    const n = p / pow;
    if (n <= 1) return pow;
    if (n <= 2) return 2 * pow;
    if (n <= 5) return 5 * pow;
    return 10 * pow;
  };

  function toast(msg) {
    const stack = $('toastStack');
    const el = document.createElement('div');
    el.className = 'toast';
    el.textContent = trTm(msg);
    stack.appendChild(el);
    setTimeout(() => { el.style.opacity = '0'; el.style.transition = 'opacity .22s'; setTimeout(() => el.remove(), 240); }, 2500);
  }

  function heatClass(val, t1, t2, t3, t4, isAlert) {
    if (isAlert) return 'heat-alert';
    if (val >= t4) return 'heat-4';
    if (val >= t3) return 'heat-3';
    if (val >= t2) return 'heat-2';
    if (val >= t1) return 'heat-1';
    return 'heat-0';
  }

  function cssVar(name) {
    return getComputedStyle(document.body).getPropertyValue(name).trim() || '#0067c0';
  }

  const PERF_WINDOW_POINTS = 60;

  function normalizeRefreshMs(ms) {
    const n = Number(ms) || 1000;
    return n <= 700 ? 500 : (n <= 2000 ? 1000 : 4000);
  }

  function formatWindowDuration() {
    const totalSec = Math.round((PERF_WINDOW_POINTS * normalizeRefreshMs(state.settings && state.settings.refreshMs)) / 1000);
    if (totalSec >= 120 && totalSec % 60 === 0) return `${totalSec / 60} 分钟`;
    return `${totalSec} 秒`;
  }

  function sliceWindow(arr, len = PERF_WINDOW_POINTS) {
    const src = Array.isArray(arr) ? arr : [];
    const tail = src.length > len ? src.slice(src.length - len) : src.slice();
    if (tail.length < len) {
      return Array(len - tail.length).fill(0).concat(tail);
    }
    return tail;
  }

  function ensureCurvePoints(arr, fallbackVal = 0) {
    if (!arr || arr.length === 0) return [fallbackVal, fallbackVal];
    if (arr.length === 1) return [arr[0], arr[0]];
    return arr;
  }

  const LIGHT_THEMES = new Set(['win11-light', 'light', 'frost', 'liquid-light', 'oat-honey']);
  const THEME_LABELS = {
    'aurora': '极光蓝紫',
    'nebula-violet': '赛博霓虹',
    'emerald-tactical': '森境极光',
    'crimson-forge': '落日熔金',
    'crimson-shadow': '赤焰黑金',
    'frost': '冰川晴岚',
    'liquid-light': '薄荷海盐',
    'oat-honey': '日落桃粉',
    'win11-light': 'Win11 清爽浅色'
  };
  const STYLE_ALIAS = {
    'pill': 'capsule',
    'sharp': 'cyber',
    'soft': 'glass',
    'embossed': 'bevel',
    'flat': 'minimal'
  };
  const STYLE_LABELS = {
    'default': '经典圆角',
    'capsule': '流光胶囊',
    'cyber': '机甲锐角',
    'glass': '柔光极简',
    'bevel': '浮雕立体',
    'minimal': '扁平轻盈'
  };
  const icoSpikeSvg = '<svg class="perf-title-ico" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round"><path d="M8.7 1.8c.4 2.4-.9 3.6-2 4.6-1 .9-1.7 1.9-1.7 3.3a3.6 3.6 0 0 0 7.2 0c0-1.6-.8-2.9-1.5-3.9-.2 1.1-.7 1.8-1.4 2-.3-2.1-.6-4.2-.6-6z"/></svg>';
  const icoMaxSvg = '<svg viewBox="0 0 12 12" width="10.5" height="10.5" fill="none" stroke="currentColor" stroke-width="1.15"><rect x="1.5" y="1.5" width="9" height="9" rx="0.8"/></svg>';
  const icoRestoreSvg = '<svg viewBox="0 0 12 12" width="10.5" height="10.5" fill="none" stroke="currentColor" stroke-width="1.1"><rect x="1.5" y="3.2" width="7.2" height="7.2" rx="0.7"/><path d="M3.5 3.2V1.8h6.7v6.7H8.7"/></svg>';
  const icoPauseSvg = '<svg class="btn-svg" viewBox="0 0 16 16"><path d="M5.5 3.5v9M10.5 3.5v9"/></svg>';
  const icoPlaySvg = '<svg class="btn-svg" viewBox="0 0 16 16"><path d="M5 3.2l7.5 4.8L5 12.8z"/></svg>';

  function parseColorToRgba(colorStr, alpha) {
    const c = (colorStr || '').trim();
    if (c.startsWith('#')) {
      const hex = c.slice(1);
      if (hex.length === 3) {
        const r = parseInt(hex[0] + hex[0], 16), g = parseInt(hex[1] + hex[1], 16), b = parseInt(hex[2] + hex[2], 16);
        return `rgba(${r}, ${g}, ${b}, ${alpha})`;
      }
      if (hex.length >= 6) {
        const r = parseInt(hex.slice(0, 2), 16), g = parseInt(hex.slice(2, 4), 16), b = parseInt(hex.slice(4, 6), 16);
        return `rgba(${r}, ${g}, ${b}, ${alpha})`;
      }
    }
    const m = c.match(/rgba?\((\d+)\s*,\s*(\d+)\s*,\s*(\d+)/i);
    if (m) return `rgba(${m[1]}, ${m[2]}, ${m[3]}, ${alpha})`;
    return `rgba(34, 211, 238, ${alpha})`;
  }

  const TM_CJK_RE = /[\u4e00-\u9fff]/;
  const TM_EN_EXACT = {
    'MaxTool 任务管理': 'MaxTool Task Manager',
    '已置顶': 'Pinned',
    '还原完整视图': 'Restore full view',
    '完整视图': 'Full view',
    '键入要搜索的名称、发布者或 PID': 'Type a name, publisher, or PID to search',
    '最小化': 'Minimize',
    '最大化 / 还原': 'Maximize / Restore',
    '最大化': 'Maximize',
    '还原': 'Restore',
    '关闭': 'Close',
    '收起导航': 'Collapse',
    '展开导航': 'Expand',
    '回进程页': 'Back to processes',
    '进程': 'Processes',
    '性能': 'Performance',
    '启动应用': 'Startup apps',
    '详细信息': 'Details',
    '核心规则': 'Core rules',
    '查文件占用': 'File locks',
    '设置': 'Settings',
    '全部': 'All',
    'GPU 活跃': 'GPU active',
    '高负载后台': 'High-load background',
    '按类型分组': 'Group by type',
    '按应用 / 后台进程 / Windows 进程分组': 'Group by Apps / Background / Windows processes',
    '运行新任务': 'Run new task',
    '后台瘦身': 'Trim background',
    '结束任务': 'End task',
    '效率模式': 'Efficiency mode',
    '冻结': 'Freeze',
    '暂停刷新': 'Pause',
    '继续刷新': 'Resume',
    '已暂停刷新': 'Refresh paused',
    '已恢复刷新': 'Refresh resumed',
    '未选中进程': 'No process selected',
    '正在采集系统进程...': 'Collecting system processes...',
    '摘要视图': 'Summary view',
    '切换迷你摘要浮窗': 'Toggle mini summary view',
    '资源监视器': 'Resource Monitor',
    '打开系统资源监视器': 'Open Windows Resource Monitor',
    '拖拽调整宽度': 'Drag to resize width',
    '禁用': 'Disable',
    '启用': 'Enable',
    '打开文件所在位置': 'Open file location',
    '刷新': 'Refresh',
    '未选中启动项': 'No startup item selected',
    '选择列': 'Select columns',
    '选择将显示在表上的列。': 'Choose which columns to display in the table.',
    '恢复默认': 'Reset defaults',
    '确定': 'OK',
    '取消': 'Cancel',
    '未选中映像': 'No image selected',
    '自动记住游戏与后台偏好': 'Remember game & background preferences',
    '设置保存在本机，随时可改回「自动」': 'Saved locally; you can switch back to Auto anytime',
    '选择删不掉的文件，立即查询占用进程': 'Pick a locked file to see which processes hold it',
    '基于 Windows Restart Manager，按需瞬扫，平时零后台开销。': 'Powered by Windows Restart Manager on demand, with zero idle overhead.',
    '选择文件查询占用': 'Pick file to inspect',
    '查询结果': 'Scan results',
    '等待选择': 'Waiting for file',
    '点击上方按钮选择具体文件即可扫描。': 'Click the button above to pick a file and scan.',
    '窗口置顶': 'Always on top',
    '开启后悬浮在其他窗口上方': 'Keep this window above other windows',
    '应用主题': 'App theme',
    '默认跟随 MaxTool 外观，也可单独指定': 'Follows MaxTool appearance by default, or pick a custom theme',
    '跟随 MaxTool': 'Follow MaxTool',
    '极光蓝紫': 'Aurora Violet',
    '赛博霓虹': 'Cyber Neon',
    '森境极光': 'Emerald Aurora',
    '落日熔金': 'Crimson Forge',
    '赤焰黑金': 'Crimson Shadow',
    '冰川晴岚': 'Glacier Frost',
    '薄荷海盐': 'Mint Sea Salt',
    '日落桃粉': 'Sunset Peach',
    'Win11 浅色': 'Win11 Light',
    'Win11 清爽浅色': 'Win11 Light',
    '经典圆角': 'Classic Rounded',
    '流光胶囊': 'Flow Pill',
    '机甲锐角': 'Mecha Sharp',
    '柔光极简': 'Soft Glass',
    '浮雕立体': 'Bevel Relief',
    '扁平轻盈': 'Flat Minimal',
    '替换系统任务管理器': 'Replace Windows Task Manager',
    '开启后按': 'Press',
    '打开本窗口': 'to open this window when enabled',
    '刷新速度': 'Update speed',
    '与系统任务管理器一致：正常为 1 秒': 'Matches Windows Task Manager: Normal is 1s',
    '高速 · 0.5s': 'High · 0.5s',
    '正常 · 1s': 'Normal · 1s',
    '低速 · 4s': 'Low · 4s',
    '输入程序名或命令，或点击下方常用入口：': 'Type a program or command, or use a quick shortcut below:',
    '浏览': 'Browse',
    '运行': 'Run',
    '以管理员权限创建此任务': 'Create this task with administrative privileges',
    '重启桌面资源管理器': 'Restart Windows Explorer',
    '打开命令提示符': 'Open Command Prompt',
    '打开服务管理': 'Open Services',
    '打开资源监视器': 'Open Resource Monitor',
    '打开系统设置': 'Open Windows Settings',
    '打开系统任务管理器': 'Open Windows Task Manager',
    '优先级与 CPU 相关性': 'Priority & CPU Affinity',
    '进程优先级': 'Process priority',
    '实时': 'Realtime',
    '高': 'High',
    '高于正常': 'Above normal',
    '正常': 'Normal',
    '低于正常': 'Below normal',
    '低': 'Low',
    '中': 'Medium',
    '非常高': 'Very high',
    '非常低': 'Very low',
    '逻辑处理器相关性': 'Logical processor affinity',
    '名称': 'Name',
    '类型': 'Type',
    '状态': 'Status',
    '发布者': 'Publisher',
    '进程名称': 'Process name',
    '命令行/路径': 'Command line / Path',
    '内存': 'Memory',
    '磁盘': 'Disk',
    '网络': 'Network',
    '显存': 'VRAM',
    'GPU 引擎': 'GPU engine',
    '电源使用情况': 'Power usage',
    '句柄': 'Handles',
    '线程': 'Threads',
    '架构': 'Arch',
    '用户名': 'User name',
    '会话 ID': 'Session ID',
    'CPU 时间': 'CPU time',
    '工作集': 'Working set',
    '专用内存': 'Private memory',
    '提交大小': 'Commit size',
    '专用 GPU 内存': 'Dedicated GPU memory',
    '共享 GPU 内存': 'Shared GPU memory',
    '基本优先级': 'Base priority',
    'I/O 读取': 'I/O reads',
    'I/O 写入': 'I/O writes',
    'I/O 其他': 'I/O other',
    'I/O 读取字节': 'I/O read bytes',
    'I/O 写入字节': 'I/O write bytes',
    'I/O 其他字节': 'I/O other bytes',
    '路径名称': 'Image path',
    '体系结构': 'Architecture',
    '电源节流': 'Power throttling',
    '描述': 'Description',
    '调度规则': 'Core rule',
    '启动影响': 'Startup impact',
    '说明': 'Details',
    '自动': 'Auto',
    '应用': 'Apps',
    '后台进程': 'Background processes',
    'Windows 进程': 'Windows processes',
    '数值': 'Values',
    '百分比': 'Percents',
    '上一页': 'Prev',
    '下一页': 'Next',
    '已复制': 'Copied',
    '复制失败': 'Copy failed',
    '已复制路径': 'Path copied',
    '已复制硬件信息': 'Hardware info copied',
    '已刷新': 'Refreshed',
    '已重置进程列宽与顺序': 'Reset process columns',
    '已重置详细信息列宽与顺序': 'Reset detail columns',
    '已重置启动项列宽与顺序': 'Reset startup columns',
    '采样中断 · 当前为上次读数': 'Sampling interrupted · showing last reading',
    '收到异常快照 · 已保留上次有效读数': 'Invalid snapshot received · keeping last valid reading',
    '▶ 恢复': '▶ Resume',
    '🛡 禁冻': '🛡 Protected',
    '❄ 冻结': '❄ Freeze',
    '关闭效率模式': 'Disable efficiency mode',
    '开启效率模式': 'Enable efficiency mode',
    '恢复运行': 'Resume process',
    '冻结进程': 'Freeze process',
    '转到进程': 'Go to process',
    '转到详细信息': 'Go to details',
    '优先 CCD0': 'Prefer CCD0',
    '优先 CCD1': 'Prefer CCD1',
    '优先小核限速': 'Prefer E-cores',
    '负载波峰回放': 'Load spike replay',
    '近 15 分钟缓存': 'Last 15 min buffer',
    '总利用率': 'Overall utilization',
    '逻辑处理器': 'Logical processors',
    '利用率': 'Utilization',
    '速度': 'Speed',
    '基准速度': 'Base speed',
    '温度': 'Temperature',
    '正常运行时间': 'Up time',
    '基准速度：': 'Base speed:',
    '插槽：': 'Sockets:',
    '内核：': 'Cores:',
    '逻辑处理器：': 'Logical processors:',
    '虚拟化：': 'Virtualization:',
    '已启用': 'Enabled',
    '已禁用': 'Disabled',
    '功耗：': 'Power:',
    '拓扑：': 'Topology:',
    '大小核': 'Hybrid P+E',
    '双 CCD': 'Dual CCD',
    '单簇': 'Uniform',
    '内存组合': 'Memory composition',
    '使用中': 'In use',
    '已缓存': 'Cached',
    '可用': 'Available',
    '已提交': 'Committed',
    '分页缓冲池': 'Paged pool',
    '非分页缓冲池': 'Non-paged pool',
    '速度：': 'Speed:',
    '已使用的插槽：': 'Slots used:',
    '外形规格：': 'Form factor:',
    '为硬件保留的内存：': 'Hardware reserved:',
    '全部物理磁盘': 'All physical disks',
    '活动时间': 'Active time',
    '磁盘传输速率（实线读 / 虚线写）': 'Disk transfer rate (solid read / dashed write)',
    '平均响应时间': 'Avg response time',
    '毫秒': 'ms',
    '读取速度': 'Read speed',
    '写入速度': 'Write speed',
    '容量：': 'Capacity:',
    '系统磁盘：': 'System disk:',
    '页面文件：': 'Page file:',
    '类型：': 'Type:',
    '是': 'Yes',
    '否': 'No',
    '吞吐量（实线接收 / 虚线发送）': 'Throughput (solid recv / dashed send)',
    '发送': 'Send',
    '接收': 'Receive',
    '链路速度': 'Link speed',
    '适配器名称：': 'Adapter name:',
    '连接类型：': 'Connection type:',
    'IPv4 地址：': 'IPv4 address:',
    'IPv6 地址：': 'IPv6 address:',
    '共享内存': 'Shared memory',
    '视频解码': 'Video Decode',
    '视频编码': 'Video Encode',
    '四引擎分图': '4-Engine graphs',
    '总视图': 'Overall view',
    '专用 GPU 内存利用率': 'Dedicated GPU memory usage',
    '共享 GPU 内存利用率': 'Shared GPU memory usage',
    'GPU 内存': 'GPU memory',
    '功耗': 'Power',
    '核心 / 显存频率：': 'Core / Mem clock:',
    '高优先级': 'High priority',
    '暂无已保存的核心规则，可在「进程」页右键进程设置。': 'No core rules saved yet. Right-click a process on the Processes tab to add one.',
    '未发现进程占用该文件。': 'No process is locking this file.',
    '· 已按住 Ctrl 暂停刷新': '· Holding Ctrl (refresh paused)'
  };
  const TM_EN_PATTERNS = [
    [/^跟随 MaxTool：(.+) · (.+)$/, (_, a, b) => `Follow MaxTool: ${TM_EN_EXACT[a] || a} · ${TM_EN_EXACT[b] || b}`],
    [/^独立配色：(.+)$/, (_, a) => `Custom theme: ${TM_EN_EXACT[a] || a}`],
    [/^磁盘 (\d+)$/, 'Disk $1'],
    [/^读 (.+)$/, 'Read $1'],
    [/^写 (.+)$/, 'Write $1'],
    [/^发送 (.+) · 接收 (.+)$/, 'Send $1 · Recv $2'],
    [/^(\d+) 次波峰(.*)$/, '$1 spikes$2'],
    [/^(.+)内的利用率 %$/, 'Utilization % over $1'],
    [/^(.+)内的内存使用量$/, 'Memory usage over $1'],
    [/^(.+)内的 CPU 波动 %$/, 'CPU spikes % over $1'],
    [/^(.+)内的引擎利用率 %$/, 'Engine utilization % over $1'],
    [/^(\d+) 秒$/, '$1s'],
    [/^(\d+) 分钟$/, '$1 min'],
    [/^([0-9.]+) KB\/秒$/, '$1 KB/s'],
    [/^([0-9.]+) MB\/秒$/, '$1 MB/s'],
    [/^([0-9.]+) 毫秒$/, '$1 ms'],
    [/^已选：(.+)$/, 'Selected: $1'],
    [/^已启用 (\d+) \/ (\d+) 项$/, 'Enabled $1 / $2 items'],
    [/^共 (\d+) 个映像$/, '$1 images total'],
    [/^共 (\d+) 个进程(.*)$/, '$1 processes$2'],
    [/^(?:第 )?(\d+) \/ (\d+) 页 · 共 (\d+) 行$/, 'Page $1 / $2 · $3 rows'],
    [/^运行中：(\d+) 个进程 · 内存 (.+)$/, 'Running: $1 processes · Memory $2'],
    [/^使用中：(.+)$/, 'In use: $1'],
    [/^已缓存：(.+)$/, 'Cached: $1'],
    [/^可用：(.+)$/, 'Available: $1'],
    [/^内存: (.+)$/, 'Memory: $1'],
    [/^优先级与相关性 · (.+)$/, 'Priority & Affinity · $1'],
    [/^查询结果 · (.+)$/, 'Scan results · $1'],
    [/^资源值已切换为：(.+)$/, (_, a) => `Resource display: ${TM_EN_EXACT[a] || a}`],
    [/^已定位「(.+)」核心规则$/, 'Located core rule for "$1"'],
    [/^· 显存 (.+)$/, '· VRAM $1'],
    [/KB\/秒/g, 'KB/s'],
    [/MB\/秒/g, 'MB/s'],
    [/毫秒/g, 'ms'],
    [/(\d+) 秒/g, '$1s'],
    [/(\d+) 分钟/g, '$1 min']
  ];
  let tmLang = 'zh-CN';
  let tmI18nMutating = false;
  let tmI18nRaf = 0;

  function ruleTopologyAvailable(rule) {
    const clusters=state.snap?.hardware?.cpuTopology?.clusters || [];
    const idx=rule==='优先 CCD0' ? 0 : (rule==='优先 CCD1' || rule==='优先小核限速') ? 1 : -1;
    return idx<0 || (clusters[idx]?.logicalIndices || []).length>0;
  }

  function normalizeTmLang(raw) {
    const s = String(raw || '').trim().toLowerCase();
    return (s === 'en' || s === 'english' || s.startsWith('en-') || s.startsWith('en_')) ? 'en-US' : 'zh-CN';
  }
  function trTm(text) {
    if (text === null || text === undefined) return '';
    const src = String(text);
    if (tmLang !== 'en-US' || !src || !TM_CJK_RE.test(src)) return src;
    const lead = (/^\s*/.exec(src) || [''])[0];
    const trail = (/\s*$/.exec(src) || [''])[0];
    const core = src.slice(lead.length, src.length - trail.length);
    if (!core) return src;
    if (Object.prototype.hasOwnProperty.call(TM_EN_EXACT, core)) return lead + TM_EN_EXACT[core] + trail;
    let out = core;
    for (const [re, rep] of TM_EN_PATTERNS) {
      if (re.test(out)) {
        re.lastIndex = 0;
        out = out.replace(re, rep);
        if (!TM_CJK_RE.test(out)) break;
      }
    }
    if (TM_CJK_RE.test(out) && Object.prototype.hasOwnProperty.call(TM_EN_EXACT, out)) {
      out = TM_EN_EXACT[out];
    }
    return lead + out + trail;
  }
  function applyTaskMgrDomLocale(root) {
    if (!root) return;
    tmI18nMutating = true;
    try {
      const attrs = ['title', 'placeholder', 'aria-label'];
      const walkEl = (el) => {
        if (!el || el.nodeType !== 1 || el.tagName === 'SCRIPT' || el.tagName === 'STYLE') return;
        for (const a of attrs) {
          if (!el.hasAttribute(a)) continue;
          const cur = el.getAttribute(a);
          if (!cur) continue;
          if (!el.__tmAttrSrc) el.__tmAttrSrc = {};
          if (!el.__tmAttrApp) el.__tmAttrApp = {};
          if (el.__tmAttrSrc[a] === undefined || cur !== el.__tmAttrApp[a]) el.__tmAttrSrc[a] = cur;
          const next = tmLang === 'en-US' ? trTm(el.__tmAttrSrc[a]) : el.__tmAttrSrc[a];
          if (cur !== next) el.setAttribute(a, next);
          el.__tmAttrApp[a] = el.getAttribute(a);
        }
      };
      walkEl(root);
      const walker = document.createTreeWalker(root, NodeFilter.SHOW_ELEMENT | NodeFilter.SHOW_TEXT);
      let node;
      while ((node = walker.nextNode())) {
        if (node.nodeType === 1) {
          walkEl(node);
        } else if (node.nodeType === 3) {
          const pEl = node.parentElement;
          const pTag = pEl?.tagName;
          if (pTag === 'SCRIPT' || pTag === 'STYLE' || pTag === 'CODE') continue;
          // MT2106-016: 严禁翻译真实进程名、发布者、可执行文件名或路径等原始数据单元格，确保搜索过滤与列表展示始终一致
          if (pEl?.closest?.('[data-no-i18n="1"], .proc-title')) continue;
          const cur = node.nodeValue;
          if (!cur || !cur.trim()) continue;
          if (node.__tmTextSrc === undefined || cur !== node.__tmTextApp) node.__tmTextSrc = cur;
          const next = tmLang === 'en-US' ? trTm(node.__tmTextSrc) : node.__tmTextSrc;
          if (cur !== next) node.nodeValue = next;
          node.__tmTextApp = node.nodeValue;
        }
      }
    } finally {
      tmI18nMutating = false;
    }
  }
  function applyTaskMgrLanguage(rawLang) {
    const nextLang = normalizeTmLang(rawLang);
    tmLang = nextLang;
    document.documentElement.lang = nextLang;
    document.body.setAttribute('data-lang', nextLang);
    document.title = nextLang === 'en-US' ? 'MaxTool Task Manager' : 'MaxTool 任务管理';
    applyTaskMgrDomLocale(document.body);
  }
  const tmLocaleObserver = new MutationObserver(() => {
    if (tmI18nMutating || tmLang !== 'en-US') return;
    if (tmI18nRaf) return;
    tmI18nRaf = requestAnimationFrame(() => {
      tmI18nRaf = 0;
      if (tmLang === 'en-US') applyTaskMgrDomLocale(document.body);
    });
  });
  if (document.body) {
    tmLocaleObserver.observe(document.body, { childList: true, subtree: true, characterData: true });
  }

  function applyResolvedTheme() {
    const s = state.settings || {};
    const host = state.hostAppearance || { theme: 'aurora', style: 'default', isLight: false, language: 'zh-CN' };
    const raw = String(s.theme || 'follow').toLowerCase();
    const isFollow = s.followMaxToolTheme !== false && (raw === 'follow' || raw === '');
    let effTheme = isFollow ? (host.theme || 'aurora') : raw;
    if (effTheme === 'light') effTheme = 'win11-light';
    if (effTheme === 'dark') effTheme = 'aurora';
    if (!THEME_LABELS[effTheme]) effTheme = 'aurora';
    const isLight = LIGHT_THEMES.has(effTheme);
    const normStyle = STYLE_ALIAS[String(host.style || '').toLowerCase()] || String(host.style || 'default').toLowerCase();
    const effStyle = STYLE_LABELS[normStyle] ? normStyle : 'default';
    // C07: 对齐主窗正式范围（字号 50%-200%、透明度 0%-100%），不再静默截断为 78%-145% 或 35% 下限
    const rawFs = Number(host.fontScale);
    const fsClamped = Number.isFinite(rawFs) && rawFs >= 50 && rawFs <= 200 ? Math.max(0.50, Math.min(2.00, rawFs / 100)) : 1;
    const rawAlpha = Number(host.cardOpacity);
    const alphaPct = Number.isFinite(rawAlpha) && rawAlpha >= 0 && rawAlpha <= 100 ? Math.round(rawAlpha) : 100;

    document.body.setAttribute('data-theme', effTheme);
    document.body.setAttribute('data-color-scheme', isLight ? 'light' : 'dark');
    document.body.setAttribute('data-ui-style', effStyle);
    document.body.style.setProperty('--tm-font-scale', fsClamped.toFixed(2));
    if (alphaPct < 100) {
      document.body.setAttribute('data-tm-alpha', String(alphaPct));
      document.body.style.setProperty('--tm-card-alpha', String(alphaPct));
      document.body.style.setProperty('--tm-card-blur', `${Math.min(14, alphaPct * 0.14).toFixed(1)}px`);
    } else {
      document.body.removeAttribute('data-tm-alpha');
      document.body.style.removeProperty('--tm-card-alpha');
      document.body.style.removeProperty('--tm-card-blur');
    }

    const sel = $('themeSelect');
    if (sel) sel.value = isFollow ? 'follow' : effTheme;
    const hint = $('themeSyncHint');
    if (hint) {
      hint.textContent = isFollow
        ? `跟随 MaxTool：${THEME_LABELS[effTheme] || effTheme} · ${STYLE_LABELS[effStyle] || effStyle}`
        : `独立配色：${THEME_LABELS[effTheme] || effTheme}`;
    }
    if (state.page === 'performance' && state.snap) renderPerformance();
    // D01: 同步宿主语言到任务管理器全部界面（含启动与热切换）
    applyTaskMgrLanguage(host.language);
  }

  function drawLineCanvas(canvas, arr, stroke, _fill, opts = {}) {
    if (!canvas) return;
    const grid = typeof opts === 'boolean' ? opts : (opts.grid !== false);
    const mini = typeof opts === 'object' && !!opts.mini;
    const vCols = typeof opts === 'object' && opts.vCols ? opts.vCols : (mini ? 0 : 10);
    const hRows = typeof opts === 'object' && opts.hRows ? opts.hRows : (mini ? 2 : 4);
    const dpr = Math.min(2, window.devicePixelRatio || 1);
    const w = canvas.clientWidth || 58;
    const h = canvas.clientHeight || 36;
    if (canvas.width !== Math.round(w * dpr) || canvas.height !== Math.round(h * dpr)) {
      canvas.width = Math.round(w * dpr);
      canvas.height = Math.round(h * dpr);
    }
    const ctx = canvas.getContext('2d');
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.clearRect(0, 0, w, h);

    const isDark = document.body.getAttribute('data-color-scheme') === 'dark';
    if (grid) {
      ctx.strokeStyle = parseColorToRgba(stroke, isDark ? 0.14 : 0.11);
      ctx.lineWidth = 1;
      for (let i = 1; i < hRows; i++) {
        const y = Math.round((h / hRows) * i) + 0.5;
        ctx.beginPath(); ctx.moveTo(0, y); ctx.lineTo(w, y); ctx.stroke();
      }
      if (vCols > 1) {
        const colW = w / vCols;
        const ptsPerCol = Math.max(1, PERF_WINDOW_POINTS / vCols);
        const shift = ((state.tickSeq || 0) * (colW / ptsPerCol)) % colW;
        for (let x = w - shift; x > 0; x -= colW) {
          const rx = Math.round(x) + 0.5;
          ctx.beginPath(); ctx.moveTo(rx, 0); ctx.lineTo(rx, h); ctx.stroke();
        }
      }
    }

    const pts = ensureCurvePoints(arr, 0);
    const maxVal = (typeof opts === 'object' && opts.maxVal > 0) ? opts.maxVal : 100;
    const step = w / Math.max(1, pts.length - 1);
    const padY = mini ? 1.5 : 2.5;
    const usableH = Math.max(4, h - padY * 2);

    ctx.beginPath();
    pts.forEach((v, i) => {
      const x = i * step;
      const y = h - padY - (Math.max(0, Math.min(maxVal, v)) / maxVal) * usableH;
      if (i === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
    });
    ctx.strokeStyle = stroke;
    ctx.lineWidth = mini ? 1.25 : 1.65;
    ctx.lineJoin = 'round';
    ctx.lineCap = 'round';
    ctx.stroke();

    ctx.lineTo(w, h);
    ctx.lineTo(0, h);
    ctx.closePath();
    const grad = ctx.createLinearGradient(0, 0, 0, h);
    grad.addColorStop(0, parseColorToRgba(stroke, isDark ? 0.28 : 0.22));
    grad.addColorStop(1, parseColorToRgba(stroke, isDark ? 0.03 : 0.04));
    ctx.fillStyle = grad;
    ctx.fill();

    if (typeof opts === 'object' && Array.isArray(opts.secondArr) && opts.secondArr.length > 0) {
      const pts2 = ensureCurvePoints(opts.secondArr, 0);
      const step2 = w / Math.max(1, pts2.length - 1);
      ctx.save();
      ctx.beginPath();
      pts2.forEach((v, i) => {
        const x = i * step2;
        const y = h - padY - (Math.max(0, Math.min(maxVal, v)) / maxVal) * usableH;
        if (i === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
      });
      ctx.strokeStyle = opts.secondStroke || stroke;
      ctx.lineWidth = mini ? 1.0 : 1.35;
      ctx.setLineDash([4, 3]);
      ctx.stroke();
      ctx.restore();
    }
  }

  function closeAllMenus() {
    ['ctxMenu', 'procColMenu', 'detailColMenu', 'startupColMenu', 'perfCtxMenu'].forEach(id => {
      const el = $(id);
      if (el) el.classList.remove('open');
    });
  }
  document.addEventListener('click', closeAllMenus);

  function copyText(text, tip) {
    if (!text) return;
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(text).then(() => toast(tip || '已复制')).catch(() => toast('复制失败'));
    } else {
      const ta = document.createElement('textarea');
      ta.value = text;
      ta.style.position = 'fixed';
      ta.style.opacity = '0';
      document.body.appendChild(ta);
      ta.select();
      try { document.execCommand('copy'); toast(tip || '已复制'); } catch (_) { toast('复制失败'); }
      ta.remove();
    }
  }

  function applyPerfNavWidth(w) {
    const split = document.querySelector('.perf-split');
    const maxW = Math.max(260, Math.round((split && split.clientWidth > 0 ? split.clientWidth : 960) * 0.48));
    const clamped = Math.max(140, Math.min(maxW, Math.round(Number(w) || 240)));
    state.perfNavWidth = clamped;
    if (split) split.style.setProperty('--perf-nav-w', clamped + 'px');
  }

  function getOrderedCols(defs, keys) {
    const map = new Map(defs.map(d => [d.key, d]));
    const out = [];
    for (const k of keys) {
      if (map.has(k)) { out.push(map.get(k)); map.delete(k); }
    }
    return out;
  }

  function getColWidth(widthMap, key, defW) {
    const v = widthMap && Number(widthMap[key]);
    return Number.isFinite(v) && v >= 48 ? Math.min(760, Math.round(v)) : defW;
  }

  function ensureColGroup(tableEl, nameKey, nameDefW, visCols, widthMap) {
    if (!tableEl) return 0;
    let cg = tableEl.querySelector('colgroup');
    if (!cg) {
      cg = document.createElement('colgroup');
      tableEl.insertBefore(cg, tableEl.firstChild);
    }
    const items = [{ key: nameKey, w: getColWidth(widthMap, nameKey, nameDefW) }]
      .concat(visCols.map(c => ({ key: c.key, w: getColWidth(widthMap, c.key, c.w || 106) })));
    let totalW = items.reduce((s, it) => s + it.w, 0);
    const scrollEl = tableEl.closest('.table-scroll');
    const availW = scrollEl && scrollEl.clientWidth > 0 ? Math.max(0, scrollEl.clientWidth - 2) : 0;
    const last = items[items.length - 1];
    if (availW > totalW && last && !(widthMap && Number.isFinite(Number(widthMap[last.key])))) {
      last.w += (availW - totalW);
      totalW = availW;
    }
    cg.innerHTML = items.map(it => `<col data-col-key="${esc(it.key)}" style="width:${it.w}px;">`).join('');
    tableEl.style.width = totalW + 'px';
    return totalW;
  }

  function sumColGroupWidth(tableEl) {
    let total = 0;
    tableEl.querySelectorAll('colgroup col').forEach(c => { total += parseFloat(c.style.width) || 0; });
    return Math.round(total);
  }

  function showResizeGuide(leftX, topY, heightPx, active) {
    const g = $('colResizeGuide');
    if (!g) return;
    g.style.left = (Math.round(leftX) - 1) + 'px';
    g.style.top = Math.round(topY) + 'px';
    g.style.height = Math.max(12, Math.round(heightPx)) + 'px';
    g.classList.toggle('is-active', !!active);
    g.style.display = 'block';
  }

  function hideResizeGuide() {
    const g = $('colResizeGuide');
    if (!g) return;
    g.style.display = 'none';
    g.classList.remove('is-active');
  }

  function autoFitCol(tableEl, colIdx, colKey, widthMap, minW) {
    let maxW = minW;
    const rows = tableEl.querySelectorAll('tr');
    const canvas = document.createElement('canvas');
    const ctx = canvas.getContext('2d');
    ctx.font = '12.5px "Segoe UI Variable Text", "Segoe UI", "Microsoft YaHei UI", sans-serif';
    rows.forEach((tr, rIdx) => {
      const cell = tr.children[colIdx];
      if (!cell) return;
      const text = (cell.textContent || '').trim();
      const extra = rIdx === 0 ? 34 : (colIdx === 0 ? 58 : 26);
      const w = Math.ceil(ctx.measureText(text).width) + extra;
      if (w > maxW) maxW = w;
    });
    const finalW = Math.max(minW, Math.min(560, maxW));
    widthMap[colKey] = finalW;
    const colEl = tableEl.querySelector(`colgroup col[data-col-key="${CSS.escape(colKey)}"]`);
    if (colEl) colEl.style.width = finalW + 'px';
    tableEl.style.width = sumColGroupWidth(tableEl) + 'px';
    saveUiPrefs();
  }

  function hitTestDivider(theadEl, clientX, clientY) {
    const theadRect = theadEl.getBoundingClientRect();
    if (clientY < theadRect.top - 2 || clientY > theadRect.bottom + 2) return null;
    const ths = Array.from(theadEl.querySelectorAll('th'));
    let best = null;
    let bestDist = Infinity;
    for (let i = 0; i < ths.length; i++) {
      const th = ths[i];
      const key = th.dataset.colKey;
      if (!key) continue;
      const rect = th.getBoundingClientRect();
      const dist = Math.abs(clientX - rect.right);
      const isLast = i === ths.length - 1;
      const hit = isLast ? (clientX >= rect.right - 9 && clientX <= rect.right + 5) : (dist <= 7);
      if (hit && dist < bestDist) {
        bestDist = dist;
        best = { th, colIdx: i, colKey: key, rect, theadRect };
      }
    }
    return best;
  }

  function wireTableHeaderInteractions(tableEl, theadEl, opts) {
    ensureColGroup(tableEl, opts.nameKey, opts.nameDefW, opts.visCols, opts.widthMap);
    theadEl._colCfg = Object.assign({ tableEl }, opts);
    const tr = theadEl.querySelector('tr');
    if (tr && opts.onHeaderCtx) tr.oncontextmenu = opts.onHeaderCtx;

    if (theadEl.dataset.colBound === '1') return;
    theadEl.dataset.colBound = '1';

    let mode = null; // null | 'resize' | 'pending' | 'reorder'
    let activePid = -1;
    let resizeInfo = null;
    let dragInfo = null;

    const clearDropMarks = () => {
      theadEl.querySelectorAll('th').forEach(x => x.classList.remove('is-drop-left', 'is-drop-right'));
    };

    const endGesture = (commit) => {
      const prevMode = mode;
      mode = null;
      if (activePid !== -1) {
        try { theadEl.releasePointerCapture(activePid); } catch (_) {}
        activePid = -1;
      }
      theadEl.classList.remove('is-col-resize-hover');
      document.body.style.cursor = '';
      hideResizeGuide();
      clearDropMarks();
      const ghost = $('colDragGhost');
      if (ghost) ghost.style.display = 'none';

      if (prevMode === 'resize' && resizeInfo) {
        state.colInteracting = false;
        state.suppressSortUntil = Date.now() + 240;
        resizeInfo = null;
        if (commit) saveUiPrefs();
      } else if (prevMode === 'reorder' && dragInfo) {
        dragInfo.th.classList.remove('is-col-dragging');
        state.colInteracting = false;
        state.suppressSortUntil = Date.now() + 240;
        const info = dragInfo;
        dragInfo = null;
        if (commit && info.dropTargetKey && info.dropTargetKey !== info.colKey) {
          const cfg = theadEl._colCfg;
          const fromIdx = cfg.orderArr.indexOf(info.colKey);
          if (fromIdx >= 0) {
            const next = cfg.orderArr.slice();
            next.splice(fromIdx, 1);
            let toIdx = next.indexOf(info.dropTargetKey);
            if (toIdx >= 0) {
              if (info.dropAfter) toIdx += 1;
              next.splice(toIdx, 0, info.colKey);
              cfg.onReorder(next);
            }
          }
        }
      } else if (prevMode === 'pending' && dragInfo) {
        const info = dragInfo;
        dragInfo = null;
        if (commit && Date.now() >= state.suppressSortUntil && info.sortKey && theadEl._colCfg?.onSort) {
          theadEl._colCfg.onSort(info.sortKey);
        }
      }
    };

    theadEl.addEventListener('pointerdown', (e) => {
      if (e.button !== 0 || !theadEl._colCfg) return;
      const cfg = theadEl._colCfg;
      const hit = hitTestDivider(theadEl, e.clientX, e.clientY);
      if (hit) {
        e.preventDefault();
        e.stopPropagation();
        // Snapshot actual rendered widths of ALL columns so zero jump occurs during resize
        const ths = Array.from(theadEl.querySelectorAll('th'));
        const cols = Array.from(cfg.tableEl.querySelectorAll('colgroup col'));
        let total = 0;
        ths.forEach((t, i) => {
          const k = t.dataset.colKey;
          const rw = Math.round(t.getBoundingClientRect().width);
          if (k) cfg.widthMap[k] = rw;
          if (cols[i]) cols[i].style.width = rw + 'px';
          total += rw;
        });
        cfg.tableEl.style.width = total + 'px';

        const scrollRect = cfg.tableEl.closest('.table-scroll')?.getBoundingClientRect();
        const guideH = scrollRect ? (scrollRect.bottom - hit.theadRect.top) : hit.theadRect.height;
        mode = 'resize';
        activePid = e.pointerId;
        state.colInteracting = true;
        resizeInfo = {
          colKey: hit.colKey,
          startX: e.clientX,
          startW: cfg.widthMap[hit.colKey] || Math.round(hit.rect.width),
          minW: hit.colKey === cfg.nameKey ? 120 : 52,
          guideTop: hit.theadRect.top,
          guideH,
          colEl: cols[hit.colIdx] || null
        };
        document.body.style.cursor = 'col-resize';
        showResizeGuide(hit.rect.right, hit.theadRect.top, guideH, true);
        try { theadEl.setPointerCapture(e.pointerId); } catch (_) {}
        return;
      }

      const th = e.target.closest('th');
      if (!th || !theadEl.contains(th)) return;
      mode = 'pending';
      activePid = e.pointerId;
      dragInfo = {
        th,
        colKey: th.dataset.colKey || '',
        sortKey: th.dataset.sortKey || '',
        draggable: th.dataset.draggable === '1',
        label: th.dataset.colLabel || th.dataset.colKey || '',
        startX: e.clientX,
        startY: e.clientY,
        dropTargetKey: null,
        dropAfter: false
      };
    });

    theadEl.addEventListener('pointermove', (e) => {
      if (!theadEl._colCfg) return;
      const cfg = theadEl._colCfg;
      if (mode === 'resize' && resizeInfo) {
        const nextW = Math.max(resizeInfo.minW, Math.min(760, Math.round(resizeInfo.startW + (e.clientX - resizeInfo.startX))));
        if (resizeInfo.colEl) resizeInfo.colEl.style.width = nextW + 'px';
        cfg.widthMap[resizeInfo.colKey] = nextW;
        cfg.tableEl.style.width = sumColGroupWidth(cfg.tableEl) + 'px';
        const thRect = theadEl.querySelector(`th[data-col-key="${CSS.escape(resizeInfo.colKey)}"]`)?.getBoundingClientRect();
        if (thRect) showResizeGuide(thRect.right, resizeInfo.guideTop, resizeInfo.guideH, true);
        return;
      }
      if ((mode === 'pending' || mode === 'reorder') && dragInfo && dragInfo.draggable) {
        if (mode === 'pending') {
          if (Math.hypot(e.clientX - dragInfo.startX, e.clientY - dragInfo.startY) < 6) return;
          mode = 'reorder';
          state.colInteracting = true;
          dragInfo.th.classList.add('is-col-dragging');
          const ghost = $('colDragGhost');
          if (ghost) {
            ghost.textContent = dragInfo.label;
            ghost.style.display = 'block';
          }
          try { theadEl.setPointerCapture(activePid); } catch (_) {}
        }
        const ghost = $('colDragGhost');
        if (ghost) {
          ghost.style.left = (e.clientX + 12) + 'px';
          ghost.style.top = (e.clientY - 14) + 'px';
        }
        clearDropMarks();
        dragInfo.dropTargetKey = null;
        const draggables = Array.from(theadEl.querySelectorAll('th[data-draggable="1"]'));
        if (draggables.length) {
          let target = draggables.find(t => {
            const r = t.getBoundingClientRect();
            return e.clientX >= r.left && e.clientX <= r.right;
          });
          if (!target) {
            const firstR = draggables[0].getBoundingClientRect();
            target = e.clientX < firstR.left ? draggables[0] : draggables[draggables.length - 1];
          }
          if (target && target.dataset.colKey !== dragInfo.colKey) {
            const r = target.getBoundingClientRect();
            dragInfo.dropAfter = e.clientX > r.left + r.width / 2;
            dragInfo.dropTargetKey = target.dataset.colKey;
            target.classList.add(dragInfo.dropAfter ? 'is-drop-right' : 'is-drop-left');
          }
        }
        return;
      }

      // Idle hover feedback
      const hit = hitTestDivider(theadEl, e.clientX, e.clientY);
      theadEl.classList.toggle('is-col-resize-hover', !!hit);
      if (hit) showResizeGuide(hit.rect.right, hit.theadRect.top, hit.theadRect.height, false);
      else hideResizeGuide();
    });

    theadEl.addEventListener('pointerup', () => endGesture(true));
    theadEl.addEventListener('pointercancel', () => endGesture(false));
    theadEl.addEventListener('pointerleave', () => {
      if (!mode) {
        theadEl.classList.remove('is-col-resize-hover');
        hideResizeGuide();
      }
    });
    theadEl.addEventListener('dblclick', (e) => {
      if (!theadEl._colCfg) return;
      const hit = hitTestDivider(theadEl, e.clientX, e.clientY);
      if (!hit) return;
      e.preventDefault();
      e.stopPropagation();
      state.suppressSortUntil = Date.now() + 260;
      const cfg = theadEl._colCfg;
      autoFitCol(cfg.tableEl, hit.colIdx, hit.colKey, cfg.widthMap, hit.colKey === cfg.nameKey ? 140 : 56);
    });
  }

  function switchPage(page, persist = true) {
    state.page = page;
    document.querySelectorAll('.nav-item[data-page]').forEach(b => b.classList.toggle('active', b.dataset.page === page));
    document.querySelectorAll('.page-view').forEach(v => v.classList.toggle('active', v.id === 'page-' + page));
    post({ action: 'setPage', page });
    if (persist) saveUiPrefs();
    if (page === 'processes') renderProcesses();
    if (page === 'performance') renderPerformance();
    if (page === 'startup') renderStartup();
    if (page === 'details') renderDetails();
    if (page === 'rules') renderRules();
    if (tmLang === 'en-US') applyTaskMgrDomLocale(document.body);
  }

  function getSelectedProc() {
    if (!state.snap || state.selectedPid == null) return null;
    return state.snap.processes.find(p => p.pid === state.selectedPid) || null;
  }

  function jumpToRule(pid, exeName) {
    state.selectedPid = pid;
    state.focusedRuleExe = exeName;
    switchPage('rules');
    setTimeout(() => {
      const el = document.querySelector(`[data-rule-exe="${CSS.escape(exeName)}"]`);
      if (el) el.scrollIntoView({ block: 'center', behavior: 'smooth' });
    }, 30);
    toast(`已定位「${exeName}」核心规则`);
  }

  function saveUiPrefs() {
    post({
      action: 'saveUiPrefs',
      procCols: state.procCols,
      detailCols: state.detailCols,
      startupCols: state.startupCols,
      procColWidths: state.procColWidths,
      detailColWidths: state.detailColWidths,
      startupColWidths: state.startupColWidths,
      perfNavWidth: state.perfNavWidth,
      groupByType: state.groupByType,
      valueMode: state.valueMode,
      lastPage: state.page,
      lastPerfTab: state.perfTab,
      cpuView: state.cpuView,
      gpuView: state.gpuView,
      showCoreLabels: !!state.showCoreLabels,
      showCorePercent: !!state.showCorePercent,
      sidebarCollapsed: !!state.sidebarCollapsed,
      procFilter: state.filter,
      procSortKey: state.sortKey,
      procSortDir: state.sortDir,
      detailSortKey: state.detailSortKey,
      detailSortDir: state.detailSortDir,
      startupSortKey: state.startupSortKey,
      startupSortDir: state.startupSortDir
    });
  }

  function openProcColMenu(ev) {
    ev.preventDefault(); ev.stopPropagation(); closeAllMenus();
    const menu = $('procColMenu');
    menu.innerHTML = procColDefs.map(c => {
      const on = state.procCols.includes(c.key);
      return `<button class="ctx-item" type="button" data-pcol="${c.key}"><span><span class="ctx-check">${on ? '✓' : ''}</span>${esc(c.label)}</span></button>`;
    }).join('') +
      '<div class="ctx-sep"></div>' +
      `<button class="ctx-item" type="button" data-vmode="value"><span><span class="ctx-check">${state.valueMode === 'value' ? '✓' : ''}</span>显示数值</span></button>` +
      `<button class="ctx-item" type="button" data-vmode="percent"><span><span class="ctx-check">${state.valueMode === 'percent' ? '✓' : ''}</span>显示百分比</span></button>` +
      '<div class="ctx-sep"></div>' +
      `<button class="ctx-item" type="button" data-preset-cols="1"><span>重置列宽与顺序</span></button>`;
    menu.style.left = Math.min(window.innerWidth - 210, ev.clientX) + 'px';
    menu.style.top = Math.min(window.innerHeight - 440, Math.max(10, ev.clientY)) + 'px';
    menu.classList.add('open');

    menu.querySelectorAll('[data-pcol]').forEach(btn => btn.onclick = (e) => {
      e.stopPropagation();
      const k = btn.dataset.pcol;
      if (state.procCols.includes(k)) state.procCols = state.procCols.filter(x => x !== k);
      else state.procCols.push(k);
      saveUiPrefs();
      renderProcesses();
      openProcColMenu({ preventDefault(){}, stopPropagation(){}, clientX: parseInt(menu.style.left)||260, clientY: parseInt(menu.style.top)||100 });
    });
    menu.querySelectorAll('[data-vmode]').forEach(btn => btn.onclick = () => {
      state.valueMode = btn.dataset.vmode;
      saveUiPrefs();
      closeAllMenus();
      renderProcesses();
      toast('资源值已切换为：' + (state.valueMode === 'value' ? '数值' : '百分比'));
    });
    menu.querySelector('[data-preset-cols]').onclick = () => {
      state.procCols = procColDefs.filter(c => c.def).map(c => c.key);
      state.procColWidths = {};
      saveUiPrefs();
      closeAllMenus();
      renderProcesses();
      toast('已重置进程列宽与顺序');
    };
  }

  const ecoLeafSvg = '<svg class="eco-leaf-ico" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.35" stroke-linecap="round" stroke-linejoin="round"><path d="M8 13.5V8.2M8 8.2C8 4.8 10.6 2.8 13.8 2.8c0 3.2-2 5.4-5.8 5.4z"/><path d="M8 9.8C8 7 5.8 5.2 2.8 5.2c0 2.8 1.8 4.6 5.2 4.6z"/></svg>';

  // 浅色/深色主题自适应 Win11 系统矢量图标（通过 CSS 变量自动换色，深色主题绝不泛白）
  const svgWinProc = '<svg class="proc-fallback-svg" viewBox="0 0 16 16" fill="none"><rect x="1.5" y="2.5" width="13" height="11" rx="1.6" style="fill:var(--ico-win-bg);stroke:var(--ico-win-border);" stroke-width="1.1"/><rect x="1.5" y="2.5" width="13" height="3" rx="1" style="fill:var(--ico-win-bar);"/><rect x="3.5" y="7.5" width="4.2" height="3.8" rx="0.6" style="fill:var(--ico-win-sub);"/></svg>';
  const svgSvcHost = '<svg class="proc-fallback-svg" viewBox="0 0 16 16" fill="none"><rect x="1.5" y="2" width="13" height="12" rx="1.8" style="fill:var(--ico-svc-bg);stroke:var(--ico-svc-border);" stroke-width="1"/><circle cx="8" cy="8" r="2.1" style="stroke:var(--ico-svc-fg);" stroke-width="1.3"/><path d="M8 3.9v1.2M8 10.9v1.2M3.9 8h1.2M10.9 8h1.2M5.1 5.1l.9.9M10 10l.9.9M10.9 5.1l-.9.9M6 10l-.9.9" style="stroke:var(--ico-svc-fg);" stroke-width="1.1" stroke-linecap="round"/></svg>';
  const svgAppGeneric = '<svg class="proc-fallback-svg" viewBox="0 0 16 16" fill="none"><rect x="1.5" y="2.5" width="13" height="11" rx="1.6" style="fill:var(--ico-app-bg);stroke:var(--ico-app-border);" stroke-width="1.1"/><path d="M1.5 5.6h13" style="stroke:var(--ico-app-bar);" stroke-width="1"/></svg>';

  function pickFallbackSvg(p) {
    const exe = (p.exeName || '').toLowerCase();
    if (exe.includes('svchost') || exe.includes('service') || exe === 'wmiprvse.exe' || exe === 'dllhost.exe') return svgSvcHost;
    if (p.protected || p.type === 'Windows 进程' || p.pid <= 4) return svgWinProc;
    return svgAppGeneric;
  }

  function renderProcIcon(p) {
    const fallback = pickFallbackSvg(p);
    if (p.iconUrl) {
      return `<img class="proc-img" src="${esc(p.iconUrl)}" alt="" loading="lazy" decoding="async" onerror="this.style.display='none';if(this.nextElementSibling)this.nextElementSibling.style.display='block'"><span class="proc-fallback-wrap" style="display:none;">${fallback}</span>`;
    }
    return fallback;
  }

  function renderStartupIcon(x) {
    if (x.iconUrl) {
      return `<img class="proc-img" src="${esc(x.iconUrl)}" alt="" loading="lazy" decoding="async" onerror="this.style.display='none';if(this.nextElementSibling)this.nextElementSibling.style.display='block'"><span class="proc-fallback-wrap" style="display:none;">${svgAppGeneric}</span>`;
    }
    return svgAppGeneric;
  }

  let received = performance.now();
  let badPacketActive = false;
  function isValidSnapshotPayload(p) {
    if (!p || typeof p !== 'object') return false;
    if (!p.hardware || typeof p.hardware !== 'object') return false;
    if (!Array.isArray(p.processes)) return false;
    // E03: 必须校验 spikes（以及可选数组 history）类型，缺失或非数组直接判无效并保留旧读数
    if (!Array.isArray(p.spikes)) return false;
    if (p.history !== undefined && !Array.isArray(p.history)) return false;
    const cpu = p.hardware.cpuTotalPercent;
    const memTotal = p.hardware.memoryTotalGb ?? p.hardware.MemoryTotalGb;
    const memUsed = p.hardware.memoryUsedGb ?? p.hardware.MemoryUsedGb;
    if (typeof cpu !== 'number' || !Number.isFinite(cpu)) return false;
    if (typeof memTotal !== 'number' || !Number.isFinite(memTotal)) return false;
    if (memUsed !== undefined && (typeof memUsed !== 'number' || !Number.isFinite(memUsed))) return false;
    if (p.hardware.cpuTopology !== undefined && (!p.hardware.cpuTopology || typeof p.hardware.cpuTopology !== 'object')) return false;
    return true;
  }
  function staleNotice(stale, reason) {
    let box = $('mtStale');
    if (!box && stale) {
      box = document.createElement('div'); box.id = 'mtStale'; box.role = 'status';
      box.style.cssText = 'position:fixed;z-index:9000;top:42px;left:50%;transform:translateX(-50%);background:#794312;color:white;padding:5px 14px;border-radius:8px;pointer-events:none';
      document.body.appendChild(box);
    }
    if (box) {
      if (stale) box.textContent = reason || '采样中断 · 当前为上次读数';
      box.hidden = !stale;
    }
  }
  setInterval(() => {
    if (document.hidden || badPacketActive) return;
    staleNotice(!state.paused && performance.now() - received > 10000);
  }, 1000);
  function ensureProcTbodyDelegation(tbody) {
    if (tbody._delegated) return;
    tbody._delegated = true;
    tbody.addEventListener('click', (e) => {
      const grpTr = e.target.closest('tr[data-type-grp]');
      if (grpTr) {
        const k = grpTr.dataset.typeGrp;
        state.collapsedTypes[k] = !state.collapsedTypes[k];
        renderProcesses();
        return;
      }
      const expBtn = e.target.closest('[data-exp-key]');
      if (expBtn) {
        e.stopPropagation();
        const k = expBtn.dataset.expKey;
        state.expanded[k] = !state.expanded[k];
        renderProcesses();
        return;
      }
      const jumpEl = e.target.closest('[data-jump-exe]');
      if (jumpEl) {
        e.stopPropagation();
        jumpToRule(Number(jumpEl.dataset.jumpPid), jumpEl.dataset.jumpExe);
        return;
      }
      const tr = e.target.closest('tr[data-pid]');
      if (tr) {
        state.selectedPid = Number(tr.dataset.pid);
        renderProcesses();
      }
    });
    tbody.addEventListener('dblclick', (e) => {
      const tr = e.target.closest('tr[data-pid]');
      const expBtn = tr && tr.querySelector('[data-exp-key]');
      if (expBtn) {
        const k = expBtn.dataset.expKey;
        state.expanded[k] = !state.expanded[k];
        renderProcesses();
      }
    });
    tbody.addEventListener('contextmenu', (ev) => {
      const tr = ev.target.closest('tr[data-pid]');
      if (tr) openRowCtx(ev, Number(tr.dataset.pid));
    });
  }
  function ensureDetailTbodyDelegation(tbody) {
    if (tbody._delegated) return;
    tbody._delegated = true;
    tbody.addEventListener('click', (e) => {
      const tr = e.target.closest('tr[data-pid]');
      if (tr) {
        state.selectedPid = Number(tr.dataset.pid);
        renderDetails();
      }
    });
    tbody.addEventListener('contextmenu', (ev) => {
      const tr = ev.target.closest('tr[data-pid]');
      if (tr) openRowCtx(ev, Number(tr.dataset.pid));
    });
  }
  function patchRowCells(tr, specs) {
    const tds = tr.children;
    for (let i = 0; i < specs.length; i++) {
      const td = tds[i];
      const sp = specs[i];
      if (!td) break;
      if (td.className !== sp.cls) td.className = sp.cls;
      if (sp.title !== undefined && td.title !== sp.title) td.title = sp.title;
      if (sp.html !== undefined) {
        if (td._lastHtml !== sp.html) { td.innerHTML = sp.html; td._lastHtml = sp.html; }
      } else {
        if (td.textContent !== sp.txt) { td.textContent = sp.txt; td._lastHtml = undefined; }
      }
    }
  }
  function buildTrFromSpecs(rowKey, cls, pid, typeGrp, specs) {
    const tr = document.createElement('tr');
    tr.dataset.rowKey = rowKey;
    if (cls) tr.className = cls;
    if (pid !== null) tr.dataset.pid = String(pid);
    if (typeGrp !== null) tr.dataset.typeGrp = typeGrp;
    for (let i = 0; i < specs.length; i++) {
      const sp = specs[i];
      const td = document.createElement('td');
      if (sp.colSpan) td.colSpan = sp.colSpan;
      if (sp.cls) td.className = sp.cls;
      if (sp.title !== undefined) td.title = sp.title;
      if (sp.html !== undefined) { td.innerHTML = sp.html; td._lastHtml = sp.html; }
      else td.textContent = sp.txt;
      tr.appendChild(td);
    }
    return tr;
  }
  function syncTableRows(tbody, rowItems, colCount) {
    const existing = tbody.children;
    const sameOrder = existing.length === rowItems.length && rowItems.every((it, idx) => existing[idx].dataset.rowKey === it.key);
    if (sameOrder && rowItems.length > 0 && tbody._lastColCount === colCount) {
      for (let i = 0; i < rowItems.length; i++) {
        const tr = existing[i];
        const it = rowItems[i];
        if (tr.className !== it.cls) tr.className = it.cls;
        patchRowCells(tr, it.cells);
      }
      return;
    }
    const pool = new Map();
    if (tbody._lastColCount === colCount) {
      for (let i = 0; i < existing.length; i++) {
        const k = existing[i].dataset.rowKey;
        if (k) pool.set(k, existing[i]);
      }
    }
    const frag = document.createDocumentFragment();
    for (let i = 0; i < rowItems.length; i++) {
      const it = rowItems[i];
      let tr = pool.get(it.key);
      if (tr && tr.children.length === it.cells.length) {
        if (tr.className !== it.cls) tr.className = it.cls;
        patchRowCells(tr, it.cells);
      } else {
        tr = buildTrFromSpecs(it.key, it.cls, it.pid, it.typeGrp, it.cells);
      }
      frag.appendChild(tr);
    }
    tbody.replaceChildren(frag);
    tbody._lastColCount = colCount;
  }
  function pageRows(tbody, list, repaint) {
    const size = 90;
    let bar = $(tbody.id+'Pages');
    if (!bar) {
      bar = document.createElement('div'); bar.id = tbody.id+'Pages';
      bar.style.cssText = 'display:flex;gap:10px;align-items:center;justify-content:center;padding:4px;position:sticky;left:0';
      bar.innerHTML = '<button type="button">上一页</button><span></span><button type="button">下一页</button>';
      const table = tbody.closest('table');
      table.before(bar);
      bar.firstChild.onclick = () => { bar.page--; repaint(); };
      bar.lastChild.onclick = () => { bar.page++; repaint(); };
    }
    const pages = Math.max(1, Math.ceil(list.length/size));
    const key = `${$('globalSearch').value}|${typeof state !== 'undefined' ? state.filter : ''}|${typeof state !== 'undefined' && state.groupByType ? 1 : 0}|${typeof state !== 'undefined' ? `${state.sortKey}:${state.sortDir}` : ''}`;
    bar.page = bar.key === key ? Math.min(pages-1,Math.max(0,bar.page)) : 0;
    bar.key = key; bar.style.display = pages > 1 ? 'flex' : 'none';
    bar.children[1].textContent = (bar.page+1)+' / '+pages+' 页 · 共 '+list.length+' 行';
    bar.firstChild.disabled = bar.page === 0;
    bar.lastChild.disabled = bar.page === pages-1;
    return list.slice(bar.page*size,(bar.page+1)*size);
  }
  function renderProcesses() {
    if (!state.snap) return;
    const hw = state.snap.hardware;
    const procs = state.snap.processes;
    const totalMemMb = Math.max(1024, (hw.memoryTotalGb || hw.MemoryTotalGb || 32) * 1024);

    const gpus = hw.gpus || [];
    const maxGpuPct = gpus.length ? Math.max(...gpus.map(g => g.utilizationPercent || 0)) : 0;
    const totalDedicatedVramMb = gpus.reduce((s, g) => s + (g.dedicatedTotalMb || 0), 0);
    const usedDedicatedVramMb = gpus.reduce((s, g) => s + (g.dedicatedUsedMb || 0), 0);
    const vramCapacityMb = Math.max(512, totalDedicatedVramMb || 8192);

    const visCols = getOrderedCols(procColDefs, state.procCols);
    const totalsPct = {
      cpuPercent: Math.round(hw.cpuTotalPercent || 0) + '%',
      memoryMb: (hw.memoryPercent || 0) + '%',
      diskMbPerSec: hw.diskSampleValid === false ? '—' : Math.round(hw.diskActivePercent || 0) + '%',
      netMbps: Math.min(99, Math.round((hw.netSendMbps + hw.netRecvMbps) / 2)) + '%',
      gpuPercent: gpus.some(g => g.sampleValid !== false) ? Math.round(maxGpuPct) + '%' : '—',
      vramMb: gpus.some(g => g.sampleValid === false) ? '—' : totalDedicatedVramMb > 0 ? Math.min(100, Math.round(usedDedicatedVramMb / totalDedicatedVramMb * 100)) + '%' : '0%',
      npuPercent: Math.round(hw.npuPercent || 0) + '%'
    };

    const procTable = $('procTable');
    const procScroll = procTable.closest('.table-scroll');
    const prevScrollTop = procScroll ? procScroll.scrollTop : 0;
    const prevScrollLeft = procScroll ? procScroll.scrollLeft : 0;

    const thead = $('procThead');
    const procHeadSig = `${state.sortKey}|${state.sortDir}|${visCols.map(c => c.key).join(',')}`;
    if (state._procHeadSig !== procHeadSig) {
      state._procHeadSig = procHeadSig;
      thead.innerHTML = '<tr>' +
        `<th class="sortable${state.sortKey === 'name' ? ' is-sorted' : ''}" data-col-key="name" data-sort-key="name" data-col-label="名称"><span class="th-inner">名称${state.sortKey === 'name' ? `<span class="th-arrow is-right">${state.sortDir === 'desc' ? '⌄' : '⌃'}</span>` : ''}</span></th>` +
        visCols.map(c => {
          const isS = state.sortKey === c.key;
          const alignRight = !!(c.metric || c.num);
          const arr = isS ? `<span class="th-arrow${alignRight ? '' : ' is-right'}">${state.sortDir === 'desc' ? '⌄' : '⌃'}</span>` : '';
          const alignCls = alignRight ? ' num-th' : (c.center ? ' center-th' : '');
          if (c.metric) {
            return `<th class="sortable${alignCls}${isS ? ' is-sorted' : ''}" data-col-key="${c.key}" data-sort-key="${c.key}" data-draggable="1" data-col-label="${esc(c.label)}"><div class="th-metric"><span class="th-pct" data-th-tot="${c.key}">${totalsPct[c.key] ?? '--'}</span><span class="th-name">${arr}${esc(c.label)}</span></div></th>`;
          }
          return `<th class="sortable${alignCls}${isS ? ' is-sorted' : ''}" data-col-key="${c.key}" data-sort-key="${c.key}" data-draggable="1" data-col-label="${esc(c.label)}"><span class="th-inner">${alignRight ? arr + esc(c.label) : esc(c.label) + arr}</span></th>`;
        }).join('') + '</tr>';

      wireTableHeaderInteractions(procTable, thead, {
        nameKey: 'name',
        nameDefW: 256,
        visCols,
        widthMap: state.procColWidths,
        orderArr: state.procCols,
        onReorder: (next) => { state.procCols = next; state._procHeadSig = ''; saveUiPrefs(); renderProcesses(); },
        onSort: (k) => {
          if (state.sortKey === k) state.sortDir = state.sortDir === 'desc' ? 'asc' : 'desc';
          else { state.sortKey = k; state.sortDir = ['name', 'type', 'publisher', 'exeName', 'path'].includes(k) ? 'asc' : 'desc'; }
          saveUiPrefs();
          renderProcesses();
        },
        onHeaderCtx: openProcColMenu
      });
    } else {
      thead.querySelectorAll('[data-th-tot]').forEach(el => {
        const nextTxt = totalsPct[el.dataset.thTot] ?? '--';
        if (el.textContent !== nextTxt) el.textContent = nextTxt;
      });
    }

    const q = $('globalSearch').value.trim().toLowerCase();
    const filtered = procs.filter(p => {
      if (q && !(p.name.toLowerCase().includes(q) || p.exeName.toLowerCase().includes(q) || (p.publisher || '').toLowerCase().includes(q) || String(p.pid).includes(q))) return false;
      if (state.filter === 'gpu') return (p.gpuPercent || 0) >= 0.1 || (p.vramMb || 0) >= 4 || (p.sharedVramMb || 0) >= 32;
      if (state.filter === 'suspect') return p.highLoad || p.vramWarn || p.powerRank >= 3;
      return true;
    });

    // 按 exeName 分组折叠多实例（对齐 Win11 的 Google Chrome (13) / QQ (4) 体验）
    const groupMap = new Map();
    for (const p of filtered) {
      const gk = (p.exeName || String(p.pid)).toLowerCase();
      let g = groupMap.get(gk);
      if (!g) {
        g = {
          key: gk, primary: p, items: [],
          cpuPercent: 0, gpuPercent: 0, npuPercent: 0, memoryMb: 0, vramMb: 0, sharedVramMb: 0,
          diskMbPerSec: 0, netMbps: 0, handles: 0, threads: 0, powerRank: 0,
          gpuEngine: '', bestGpuPct: 0, highLoad: false, vramWarn: false, ecoMode: false, frozen: false
        };
        groupMap.set(gk, g);
      }
      g.items.push(p);
      g.cpuPercent += p.cpuPercent || 0;
      g.gpuPercent = Math.min(100, g.gpuPercent + (p.gpuPercent || 0));
      g.npuPercent += p.npuPercent || 0;
      g.memoryMb += p.memoryMb || 0;
      g.vramMb += p.vramMb || 0;
      g.sharedVramMb += p.sharedVramMb || 0;
      g.diskMbPerSec += p.diskMbPerSec || 0;
      g.netMbps += p.netMbps || 0;
      g.handles += p.handles || 0;
      g.threads += p.threads || 0;
      if ((p.gpuPercent || 0) >= g.bestGpuPct && p.gpuEngine) {
        g.bestGpuPct = p.gpuPercent || 0;
        g.gpuEngine = p.gpuEngine;
      }
      if (p.powerRank > g.powerRank) g.powerRank = p.powerRank;
      if (p.highLoad) g.highLoad = true;
      if (p.vramWarn) g.vramWarn = true;
      if (p.ecoMode) g.ecoMode = true;
      if (p.frozen) g.frozen = true;
      if (!g.primary.iconUrl && p.iconUrl) g.primary = p;
      else if (p.memoryMb > g.primary.memoryMb && (p.iconUrl || !g.primary.iconUrl)) g.primary = p;
    }

    const groups = Array.from(groupMap.values());
    const mul = state.sortDir === 'desc' ? -1 : 1;
    const sortVal = (g, k) => {
      if (k === 'powerUsage') return g.powerRank || 0;
      if (['name', 'type', 'publisher', 'exeName', 'path', 'arch', 'gpuEngine'].includes(k)) return String(g.primary[k] || g[k] || '');
      return Number(g[k] ?? g.primary[k]) || 0;
    };
    groups.sort((a, b) => {
      const av = sortVal(a, state.sortKey), bv = sortVal(b, state.sortKey);
      return (typeof av === 'string' ? av.localeCompare(bv) : (av - bv)) * mul;
    });

    const rows = [];
    for (const g of groups) {
      const hasKids = g.items.length > 1;
      const isExp = !!state.expanded[g.key] || (!!q && hasKids);
      const merged = Object.assign({}, g.primary, {
        cpuPercent: g.cpuPercent, gpuPercent: g.gpuPercent, npuPercent: g.npuPercent,
        memoryMb: g.memoryMb, vramMb: g.vramMb, sharedVramMb: g.sharedVramMb,
        gpuEngine: g.gpuEngine || g.primary.gpuEngine || '',
        diskMbPerSec: g.diskMbPerSec, netMbps: g.netMbps,
        handles: g.handles, threads: g.threads, powerRank: g.powerRank,
        powerUsage: g.powerRank >= 4 ? '非常高' : g.powerRank === 3 ? '高' : g.powerRank === 2 ? '中' : g.powerRank === 1 ? '低' : '非常低',
        highLoad: g.highLoad, vramWarn: g.vramWarn, ecoMode: g.ecoMode, frozen: g.frozen && g.items.every(x => x.frozen)
      });
      rows.push({ p: merged, gKey: g.key, hasKids, isExp, count: g.items.length, isChild: false });
      if (hasKids && isExp) {
        g.items.slice().sort((a, b) => (b.memoryMb || 0) - (a.memoryMb || 0)).forEach(child => {
          rows.push({ p: child, gKey: g.key, hasKids: false, isExp: false, count: 1, isChild: true });
        });
      }
    }

    const tbody = $('procTbody');
    ensureProcTbodyDelegation(tbody);
    const isPct = state.valueMode === 'percent';

    const buildProcRowItem = ({ p, gKey, hasKids, isExp, count, isChild }) => {
      const cls = [p.pid === state.selectedPid ? 'is-selected' : '', p.frozen ? 'is-frozen' : ''].filter(Boolean).join(' ');
      const badge = p.protected ? '<span class="badge b-muted">系统保护</span>'
        : p.antiCheat ? '<span class="badge b-warn">反作弊</span>'
        : p.frozen ? '<span class="badge b-blue">已冻结</span>'
        : p.ecoMode ? `<span title="效率模式">${ecoLeafSvg}</span>`
        : p.vramWarn ? '<span class="badge b-red">高显存</span>'
        : p.highLoad ? '<span class="badge b-red">高负载</span>'
        : p.rule !== '自动' ? `<span class="badge b-green" style="cursor:pointer;" data-jump-exe="${esc(p.exeName)}" data-jump-pid="${p.pid}">${esc(p.rule)}</span>` : '';

      const treeCtrl = hasKids
        ? `<button class="tree-btn" type="button" data-exp-key="${esc(gKey)}">${isExp ? '⌄' : '›'}</button>`
        : (isChild ? '' : '<span class="tree-spacer"></span>');
      const countTxt = hasKids ? `<span class="proc-count">(${count})</span>` : '';
      const nameHtml = `<div class="cell-name-inner${isChild ? ' is-child' : ''}">${treeCtrl}${renderProcIcon(p)}<span class="proc-title" data-no-i18n="1">${esc(p.name)}${countTxt}</span></div>`;

      const cells = [{ cls: 'cell-name', title: `${p.exeName} · PID ${p.pid}`, html: nameHtml }];
      for (let i = 0; i < visCols.length; i++) {
        const c = visCols[i];
        switch (c.key) {
          case 'type': cells.push({ cls: 'cell-muted', txt: String(p.type || '') }); break;
          case 'status': cells.push({ cls: 'center', html: badge }); break;
          case 'publisher': cells.push({ cls: 'cell-muted', html: `<span data-no-i18n="1">${esc(String(p.publisher || '—'))}</span>` }); break;
          case 'pid': cells.push({ cls: 'num', txt: String(p.pid) }); break;
          case 'exeName': cells.push({ cls: 'cell-muted', html: `<span data-no-i18n="1">${esc(String(p.exeName || ''))}</span>` }); break;
          case 'path': cells.push({ cls: 'cell-muted', html: `<span data-no-i18n="1">${esc(String(p.path || '—'))}</span>` }); break;
          case 'cpuPercent': cells.push({ cls: `num ${heatClass(p.cpuPercent, 1, 5, 12, 25, p.highLoad && p.cpuPercent >= 12)}`, txt: p.cpuPercent.toFixed(1) + '%' }); break;
          case 'memoryMb': cells.push({ cls: `num ${heatClass(p.memoryMb, 200, 600, 1500, 4000, false)}`, txt: isPct ? (p.memoryMb / totalMemMb * 100).toFixed(1) + '%' : fmtMem(p.memoryMb) }); break;
          case 'diskMbPerSec': cells.push({ cls: `num ${heatClass(p.diskMbPerSec, 0.2, 4, 15, 35, p.diskMbPerSec >= 30)}`, txt: isPct ? Math.min(99, p.diskMbPerSec / 2).toFixed(1) + '%' : p.diskMbPerSec.toFixed(1) + ' MB/s' }); break;
          case 'netMbps': cells.push({ cls: 'num', txt: p.netSampleValid ? (p.netMbps.toFixed(1) + ' Mbps') : '—' }); break;
          case 'gpuPercent': cells.push({ cls: `num ${heatClass(p.gpuPercent || 0, 0.5, 4, 12, 38, false)}`, txt: p.gpuSampleValid === false ? '—' : (p.gpuPercent || 0).toFixed(1) + '%' }); break;
          case 'vramMb': cells.push({ cls: `num ${heatClass(p.vramMb || 0, 80, 320, 1100, 3600, p.vramWarn)}`, txt: isPct ? ((p.vramMb || 0) / vramCapacityMb * 100).toFixed(1) + '%' : fmtMem(p.vramMb || 0) }); break;
          case 'gpuEngine': cells.push({ cls: 'cell-muted', txt: String(p.gpuEngine || '—') }); break;
          case 'npuPercent': cells.push({ cls: 'num', txt: p.npuSampleValid ? ((p.npuPercent || 0).toFixed(1) + '%') : '—' }); break;
          case 'powerUsage': cells.push({ cls: heatClass(p.powerRank, 1, 2, 3, 4, false), txt: String(p.powerUsage || '') }); break;
          case 'handles': cells.push({ cls: 'num', txt: String(p.handles) }); break;
          case 'threads': cells.push({ cls: 'num', txt: String(p.threads) }); break;
          case 'arch': cells.push({ cls: '', txt: String(p.arch || '') }); break;
          default: cells.push({ cls: '', txt: '—' }); break;
        }
      }
      return { key: `${isChild ? 'c' : 'g'}:${gKey}:${p.pid}`, cls, pid: p.pid, typeGrp: null, cells };
    };

    const allRowItems = [];
    if (!rows.length) {
      pageRows(tbody, [], renderProcesses);
      allRowItems.push({
        key: 'empty',
        cls: '',
        pid: null,
        typeGrp: null,
        cells: [{ colSpan: visCols.length + 1, cls: '', html: '<div style="text-align:center;padding:34px;color:var(--text-muted);">没有匹配的进程</div>' }]
      });
    } else if (state.groupByType) {
      const buckets = [
        { key: '应用', items: [] },
        { key: '后台进程', items: [] },
        { key: 'Windows 进程', items: [] }
      ];
      const bMap = new Map(buckets.map(b => [b.key, b]));
      for (const r of rows) {
        const t = r.p.type === '应用' ? '应用' : (r.p.type === 'Windows 进程' || r.p.protected ? 'Windows 进程' : '后台进程');
        bMap.get(t).items.push(r);
      }
      const bucketHeaderMap = new Map();
      const collapsedHeaders = [];
      const flatProcs = [];
      for (const b of buckets) {
        if (!b.items.length) continue;
        const isCol = !!state.collapsedTypes[b.key];
        const topCount = b.items.filter(x => !x.isChild).length;
        const hdr = {
          key: `grp:${b.key}`,
          cls: 'group-header-row',
          pid: null,
          typeGrp: b.key,
          cells: [{ colSpan: visCols.length + 1, cls: '', html: `${isCol ? '›' : '⌄'} ${esc(b.key)} <span class="proc-count">${topCount}</span>` }]
        };
        bucketHeaderMap.set(b.key, hdr);
        if (isCol) {
          collapsedHeaders.push(hdr);
        } else {
          for (const it of b.items) flatProcs.push({ bucketKey: b.key, item: it });
        }
      }
      const pagedProcs = pageRows(tbody, flatProcs, renderProcesses);
      const bar = $(tbody.id + 'Pages');
      const curPage = bar ? (bar.page || 0) : 0;
      const emittedHdr = new Set();
      if (curPage === 0) {
        for (const hdr of collapsedHeaders) {
          allRowItems.push(hdr);
          emittedHdr.add(hdr.typeGrp);
        }
      }
      for (const entry of pagedProcs) {
        if (!emittedHdr.has(entry.bucketKey)) {
          allRowItems.push(bucketHeaderMap.get(entry.bucketKey));
          emittedHdr.add(entry.bucketKey);
        }
        allRowItems.push(buildProcRowItem(entry.item));
      }
    } else {
      const visible = pageRows(tbody, rows, renderProcesses);
      for (const it of visible) allRowItems.push(buildProcRowItem(it));
    }
    const rowItems = allRowItems;

    syncTableRows(tbody, rowItems, visCols.length + 1);
    if (procScroll) {
      procScroll.scrollTop = prevScrollTop;
      procScroll.scrollLeft = prevScrollLeft;
    }

    const vramSummary = totalDedicatedVramMb > 0 ? ` · 显存 ${fmtMem(usedDedicatedVramMb)} / ${fmtMem(totalDedicatedVramMb)}` : '';
    const freezeTag = state.ctrlHeld ? ' · 已按住 Ctrl 暂停刷新' : '';
    $('statusCount').textContent = `运行中：${procs.length} 个进程 · 内存 ${hw.memoryUsedGb.toFixed(1)} / ${hw.memoryTotalGb.toFixed(0)} GB${vramSummary}${freezeTag}`;
    updateCmdBar();
  }

  function updateCmdBar() {
    const p = getSelectedProc();
    const bk = $('cmdKill'), be = $('cmdEco'), bf = $('cmdFreeze'), bj = $('cmdRuleJump');
    if (!p) {
      bk.disabled = be.disabled = bf.disabled = bj.disabled = true;
      $('statusSelected').textContent = '未选中进程';
      return;
    }
    $('statusSelected').textContent = `已选：${p.name} · PID ${p.pid}`;
    bk.disabled = p.protected;
    be.disabled = p.protected;
    be.classList.toggle('is-active', p.ecoMode);
    bj.disabled = p.protected;
    bf.disabled = p.protected || p.antiCheat;
    bf.textContent = p.frozen ? '▶ 恢复' : (p.antiCheat ? '🛡 禁冻' : '❄ 冻结');
  }

  function openRowCtx(ev, pid) {
    ev.preventDefault(); ev.stopPropagation(); closeAllMenus();
    state.selectedPid = pid;
    if (state.page === 'processes') renderProcesses();
    if (state.page === 'details') renderDetails();
    const p = getSelectedProc();
    if (!p) return;
    const menu = $('ctxMenu');
    menu.innerHTML =
      `<button class="ctx-item" type="button" data-act="switch-to">切换至</button>` +
      `<button class="ctx-item" type="button" ${p.protected || p.antiCheat ? 'disabled' : ''} data-act="restart">重新启动</button>` +
      `<button class="ctx-item is-danger" type="button" ${p.protected ? 'disabled' : ''} data-act="kill">结束任务</button>` +
      '<div class="ctx-sep"></div>' +
      `<button class="ctx-item" type="button" ${p.protected ? 'disabled' : ''} data-act="eco">${p.ecoMode ? '关闭效率模式' : '开启效率模式'}</button>` +
      `<button class="ctx-item" type="button" ${p.protected || p.antiCheat ? 'disabled' : ''} data-act="freeze">${p.frozen ? '恢复运行' : '冻结进程'}</button>` +
      `<button class="ctx-item" type="button" ${p.protected ? 'disabled' : ''} data-act="trim">定向瘦身内存</button>` +
      `<button class="ctx-item" type="button" ${p.protected ? 'disabled' : ''} data-act="prio-aff">设置优先级 / 相关性</button>` +
      '<div class="ctx-sep"></div>' +
      `<button class="ctx-item" type="button" ${p.protected || !ruleTopologyAvailable('优先 CCD0') ? 'disabled' : ''} data-act="rule-ccd0">设为：优先 CCD0</button>` +
      `<button class="ctx-item" type="button" ${p.protected || !ruleTopologyAvailable('优先 CCD1') ? 'disabled' : ''} data-act="rule-ccd1">设为：优先 CCD1</button>` +
      `<button class="ctx-item" type="button" ${p.protected || !ruleTopologyAvailable('优先小核限速') ? 'disabled' : ''} data-act="rule-limit">设为：优先小核限速</button>` +
      `<button class="ctx-item" type="button" ${p.protected ? 'disabled' : ''} data-act="rule-jump">去核心规则配置</button>` +
      '<div class="ctx-sep"></div>' +
      `<button class="ctx-item" type="button" data-act="locate">打开文件所在位置</button>` +
      `<button class="ctx-item" type="button" ${!p.path ? 'disabled' : ''} data-act="copy-path">复制文件路径</button>` +
      `<button class="ctx-item" type="button" data-act="search-online">在线搜索</button>` +
      `<button class="ctx-item" type="button" ${!p.path ? 'disabled' : ''} data-act="properties">属性</button>` +
      `<button class="ctx-item" type="button" data-act="switch">${state.page === 'details' ? '转到进程' : '转到详细信息'}</button>`;
    menu.style.left = Math.min(window.innerWidth - 220, ev.clientX) + 'px';
    menu.style.top = Math.min(window.innerHeight - 460, Math.max(10, ev.clientY)) + 'px';
    menu.classList.add('open');

    menu.querySelectorAll('[data-act]').forEach(btn => btn.onclick = () => {
      closeAllMenus();
      const act = btn.dataset.act;
      if (act === 'switch-to') post({ action: 'switchToProc', pid: p.pid });
      if (act === 'restart') post({ action: 'restartProc', pid: p.pid });
      if (act === 'kill') post({ action: 'killTree', pid: p.pid });
      if (act === 'eco') post({ action: 'setEco', pid: p.pid, eco: !p.ecoMode });
      if (act === 'freeze' && !p.protected && !p.antiCheat) post({ action: 'setFreeze', pid: p.pid, processIdentity: p.processIdentity, freeze: !p.frozen });
      if (act === 'trim') post({ action: 'trimOne', pid: p.pid });
      if (act === 'prio-aff') openAffinityModal(p);
      if (act === 'rule-ccd0') post({ action: 'applyRule', exeName: p.exeName, rule: '优先 CCD0', pid: p.pid });
      if (act === 'rule-ccd1') post({ action: 'applyRule', exeName: p.exeName, rule: '优先 CCD1', pid: p.pid });
      if (act === 'rule-limit') post({ action: 'applyRule', exeName: p.exeName, rule: '优先小核限速', pid: p.pid });
      if (act === 'rule-jump') jumpToRule(p.pid, p.exeName);
      if (act === 'locate') post({ action: 'openLocation', path: p.path });
      if (act === 'copy-path') copyText(p.path, '已复制路径');
      if (act === 'search-online') post({ action: 'searchOnline', query: `${p.exeName} ${p.name}` });
      if (act === 'properties') post({ action: 'openProperties', path: p.path });
      if (act === 'switch') switchPage(state.page === 'details' ? 'processes' : 'details');
    });
  }

  // Scope all modal interaction to the foreground dialog; background shortcuts must never dispatch.
  let activeDialog = null;
  function modalControls(root) {
    return Array.from(root.querySelectorAll('button:not(:disabled),input:not(:disabled),select:not(:disabled),textarea:not(:disabled),a[href],[tabindex]'))
      .filter(el => el.tabIndex >= 0 && !el.inert && el.getClientRects().length);
  }
  function openScopedModal(id) {
    const box = $(id);
    if (!box || (activeDialog && activeDialog.box === box)) return;
    if (activeDialog) closeScopedModal(activeDialog.box.id);
    const opener = document.activeElement;
    const peers = Array.from(box.parentElement.children).filter(el => el !== box && !['SCRIPT','STYLE','LINK'].includes(el.tagName));
    activeDialog = { box, opener, peers: peers.map(el => [el, el.inert]) };
    peers.forEach(el => { el.inert = true; });
    box.setAttribute('role', 'dialog'); box.setAttribute('aria-modal', 'true');
    box.tabIndex = -1; box.classList.add('open');
    const first = id === 'runModal' ? $('runInput') : modalControls(box)[0];
    (first || box).focus();
  }
  function closeScopedModal(id) {
    if (!activeDialog || activeDialog.box.id !== id) return;
    const { box, opener, peers } = activeDialog; activeDialog = null;
    box.classList.remove('open'); box.removeAttribute('aria-modal');
    for (const [el, old] of peers) el.inert = old;
    if (opener && opener.isConnected && !opener.closest('[inert]')) opener.focus();
  }
  function handleScopedModalKey(e) {
    if (!activeDialog) return false;
    const box = activeDialog.box;
    if (e.key === 'Escape') { e.preventDefault(); closeScopedModal(box.id); }
    else if (e.key === 'Tab') {
      const els = modalControls(box);
      const i = els.indexOf(document.activeElement);
      if (!els.length || i < 0 || (e.shiftKey ? i === 0 : i === els.length - 1)) {
        e.preventDefault(); (els[e.shiftKey ? els.length - 1 : 0] || box).focus();
      }
    } else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'f') e.preventDefault();
    return true;
  }
  document.addEventListener('focusin', e => {
    if (activeDialog && !activeDialog.box.contains(e.target)) (modalControls(activeDialog.box)[0] || activeDialog.box).focus();
  });
  // End scoped modal interaction.
  function openAffinityModal(p) {
    state.affTargetPid = p.pid;
    state.affSelectedPrio = 'normal';
    $('affModalTitle').textContent = `优先级与相关性 · ${p.exeName}`;
    document.querySelectorAll('#affPrioRow [data-prio]').forEach(b => b.classList.toggle('active', b.dataset.prio === 'normal'));
    const topo = state.snap?.hardware?.cpuTopology || { logicalProcessors: 8, clusters: [] };
    const total = Math.max(1, Math.min(64, topo.logicalProcessors || 8));
    const clusters = topo.clusters || [];
    const quickBox = $('affQuickBtns');
    quickBox.innerHTML = `<button class="filter-pill" type="button" data-aff-q="all">全选</button>` +
      clusters.map((cl, i) => `<button class="filter-pill" type="button" data-aff-q="c${i}">${esc(cl.label)}</button>`).join('');
    quickBox.querySelectorAll('[data-aff-q]').forEach(b => b.onclick = () => {
      const q = b.dataset.affQ;
      const allow = q === 'all' ? null : new Set((clusters[Number(q.slice(1))]?.logicalIndices) || []);
      document.querySelectorAll('#affCoreGrid input[type="checkbox"]').forEach(chk => {
        const idx = Number(chk.dataset.coreIdx);
        chk.checked = !allow || allow.has(idx);
      });
    });
    $('affCoreGrid').innerHTML = Array.from({ length: total }, (_, i) =>
      `<label><input type="checkbox" data-core-idx="${i}" checked><span>CPU ${i}</span></label>`
    ).join('');
    openScopedModal('affinityModal');
    post({ action: 'getProcPriorityAffinity', pid: p.pid });
  }

  function applyAffinityPayload(pl) {
    if (!pl || pl.pid !== state.affTargetPid) return;
    if (pl.priority) {
      state.affSelectedPrio = pl.priority;
      document.querySelectorAll('#affPrioRow [data-prio]').forEach(b => b.classList.toggle('active', b.dataset.prio === pl.priority));
    }
    try {
      const mask = BigInt(pl.mask || '0');
      if (mask > 0n) {
        document.querySelectorAll('#affCoreGrid input[type="checkbox"]').forEach(chk => {
          const idx = BigInt(Number(chk.dataset.coreIdx));
          chk.checked = ((mask >> idx) & 1n) === 1n;
        });
      }
    } catch (_) {}
  }

  function toggleSummaryMode(force) {
    const next = typeof force === 'boolean' ? force : !state.summaryMode;
    if (next === state.summaryMode) return;
    state.summaryMode = next;
    document.body.classList.toggle('is-summary-view', next);
    if (next && state.page !== 'performance') switchPage('performance');
    post({ action: 'setSummaryMode', enabled: next });
  }

  function renderPerformance() {
    if (!state.snap) return;
    const hw = state.snap.hardware;
    const hist = state.snap.history || [];
    const recent = hist.slice(-PERF_WINDOW_POINTS);
    const winLabel = formatWindowDuration();
    const cpuArr = sliceWindow(recent.map(h => h.cpuPercent), PERF_WINDOW_POINTS);
    const memArr = sliceWindow(recent.map(h => h.memoryPercent), PERF_WINDOW_POINTS);
    const diskArr = sliceWindow(recent.map(h => h.diskPercent), PERF_WINDOW_POINTS);
    const diskReadArr = sliceWindow(recent.map(h => h.diskReadMbPerSec || 0), PERF_WINDOW_POINTS);
    const diskWriteArr = sliceWindow(recent.map(h => h.diskWriteMbPerSec || 0), PERF_WINDOW_POINTS);
    const netSendArr = sliceWindow(recent.map(h => h.netSendMbps || 0), PERF_WINDOW_POINTS);
    const netRecvArr = sliceWindow(recent.map(h => h.netRecvMbps != null ? h.netRecvMbps : (h.netMbps || 0)), PERF_WINDOW_POINTS);
    const netMaxMbps = niceCeil(Math.max(...netSendArr, ...netRecvArr, 0.5), 0.5);
    const diskRateMax = niceCeil(Math.max(...diskReadArr, ...diskWriteArr, 0.5), 0.5);
    const npuArr = sliceWindow(recent.map(h => h.npuPercent || 0), PERF_WINDOW_POINTS);
    const gpuSeries = (hw.gpus || []).map((g, idx) =>
      sliceWindow(recent.map(h => (Array.isArray(h.gpuPercents) && h.gpuPercents[idx] != null) ? h.gpuPercents[idx] : 0), PERF_WINDOW_POINTS)
    );
    const gpuDedSeries = (hw.gpus || []).map((g, idx) =>
      sliceWindow(recent.map(h => (Array.isArray(h.gpuDedicatedUsedMb) && h.gpuDedicatedUsedMb[idx] != null) ? h.gpuDedicatedUsedMb[idx] : (g.dedicatedUsedMb || 0)), PERF_WINDOW_POINTS)
    );
    const gpuShSeries = (hw.gpus || []).map((g, idx) =>
      sliceWindow(recent.map(h => (Array.isArray(h.gpuSharedUsedMb) && h.gpuSharedUsedMb[idx] != null) ? h.gpuSharedUsedMb[idx] : (g.sharedUsedMb || 0)), PERF_WINDOW_POINTS)
    );

    if (state.perfTab.startsWith('gpu-')) {
      const giChk = Number(state.perfTab.split('-')[1]);
      if (!Number.isFinite(giChk) || giChk < 0 || giChk >= (hw.gpus || []).length) {
        state.perfTab = (hw.gpus && hw.gpus.length > 0) ? 'gpu-0' : 'cpu';
      }
    }
    if (state.perfTab.startsWith('disk-')) {
      const diChk = Number(state.perfTab.split('-')[1]);
      if (!Array.isArray(hw.disks) || !Number.isFinite(diChk) || diChk < 0 || diChk >= hw.disks.length) {
        state.perfTab = (Array.isArray(hw.disks) && hw.disks.length > 0) ? 'disk-0' : 'disk';
      }
    }

    const cards = [
      { id: 'cpu', title: 'CPU', val: `${hw.cpuTotalPercent.toFixed(0)}%${hw.cpuCurrentSpeedGhz ? ` · ${hw.cpuCurrentSpeedGhz.toFixed(2)} GHz` : ''}`, sub: hw.cpuTempC ? `${Math.round(hw.cpuTempC)}°C` : '', arr: cpuArr, c: '--cpu-line', f: '--cpu-fill', maxVal: 100 },
      { id: 'mem', title: '内存', val: `${hw.memoryUsedGb.toFixed(1)}/${hw.memoryTotalGb.toFixed(0)} GB (${hw.memoryPercent}%)`, sub: hw.memoryType || '', arr: memArr, c: '--mem-line', f: '--mem-fill', maxVal: 100 }
    ];
    if (Array.isArray(hw.disks) && hw.disks.length > 0) {
      hw.disks.forEach((d, di) => {
        const dArr = sliceWindow(recent.map(h => (Array.isArray(h.diskPercents) && h.diskPercents[di] != null) ? h.diskPercents[di] : 0), PERF_WINDOW_POINTS);
        const dt = d.temperatureC || hw.diskTempC;
        cards.push({ id: 'disk-' + di, title: d.label || `磁盘 ${di}`, val: `${(d.activePercent || 0).toFixed(0)}%${dt ? ` · ${Math.round(dt)}°C` : ''}`, sub: d.mediaType || `读 ${fmtDiskSpeed(d.readMbPerSec)}`, arr: dArr, c: '--disk-line', f: '--disk-fill', maxVal: 100 });
      });
    } else {
      cards.push({ id: 'disk', title: '磁盘', val: `${hw.diskSampleValid === false ? '—' : hw.diskActivePercent.toFixed(0) + '%'}${hw.diskTempC ? ` · ${Math.round(hw.diskTempC)}°C` : ''}`, sub: `读 ${fmtDiskSpeed(hw.diskReadMbPerSec)}`, arr: diskArr, c: '--disk-line', f: '--disk-fill', maxVal: 100 });
    }
    cards.push({ id: 'net', title: hw.netAdapterName || '网络', val: `发送 ${fmtNetRate(hw.netSendMbps)} · 接收 ${fmtNetRate(hw.netRecvMbps)}`, sub: hw.netLinkSpeed, arr: netRecvArr, secondArr: netSendArr, c: '--net-line', f: '--net-fill', maxVal: netMaxMbps });
    if (hw.hasNpu) {
      cards.push({ id: 'npu', title: 'NPU 0', val: `${hw.npuPercent.toFixed(0)}%`, sub: hw.npuName, arr: npuArr, c: '--npu-line', f: '--npu-fill', maxVal: 100 });
    }
    (hw.gpus || []).forEach((g, i) => {
      const tempTxt = g.temperatureC != null ? ` (${Math.round(g.temperatureC)}°C)` : '';
      const vramSub = g.dedicatedTotalMb > 0 ? ` · ${fmtMem(g.dedicatedUsedMb || 0)}/${fmtMem(g.dedicatedTotalMb)}` : '';
      cards.push({
        id: 'gpu-' + i,
        title: `GPU ${i}`,
        val: `${g.sampleValid === false ? '—' : Math.round(g.utilizationPercent || 0) + '%'}${tempTxt}${vramSub}`,
        sub: g.name,
        arr: gpuSeries[i],
        c: i === 0 ? '--gpu-line' : '--igpu-line',
        f: i === 0 ? '--gpu-fill' : '--igpu-fill',
        maxVal: 100
      });
    });
    const spikeCount = Array.isArray(state.snap.spikes) ? state.snap.spikes.length : 0;
    cards.push({ id: 'stutter', title: '负载波峰回放', iconHtml: icoSpikeSvg, val: `${spikeCount} 次波峰${hw.currentFps > 0 ? ` · ${Math.round(hw.currentFps)} FPS` : ''}`, sub: '近 15 分钟缓存', arr: cpuArr, c: '--danger', f: '--danger-soft', maxVal: 100 });

    const nav = $('perfNavList');
    const navSig = cards.map(c => c.id).join('|');
    if (!nav._perfNavWired) {
      nav._perfNavWired = true;
      const activateTabBtn = (btn) => {
        if (!btn) return;
        const nextTab = btn.dataset.ptab;
        if (state.perfTab !== nextTab) {
          state.perfTab = nextTab;
          nav.querySelectorAll('[data-ptab]').forEach(x => x.classList.toggle('active', x.dataset.ptab === nextTab));
          saveUiPrefs();
          renderPerformance();
        }
      };
      nav.addEventListener('pointerdown', (e) => {
        if (e.button !== 0) return;
        activateTabBtn(e.target.closest('[data-ptab]'));
      });
      // 无障碍 invoke / 键盘 Enter & Space 兜底
      nav.addEventListener('click', (e) => {
        activateTabBtn(e.target.closest('[data-ptab]'));
      });
    }
    if (state._perfNavSig !== navSig) {
      state._perfNavSig = navSig;
      const prevNavScroll = nav.scrollTop;
      nav.innerHTML = cards.map(c =>
        `<button class="perf-card-btn${state.perfTab === c.id ? ' active' : ''}" style="--m-accent:var(${c.c});" type="button" data-ptab="${c.id}">` +
          `<canvas class="mini-canvas" id="mini-${c.id}"></canvas>` +
          `<div class="perf-card-meta"><div class="perf-card-title">${c.iconHtml || ''}${esc(c.title)}</div><div class="perf-card-sub" style="${c.sub ? '' : 'display:none;'}">${esc(c.sub || '')}</div><div class="perf-card-val">${esc(c.val)}</div></div>` +
        `</button>`
      ).join('');
      nav.scrollTop = prevNavScroll;
    } else {
      cards.forEach(c => {
        const btn = nav.querySelector(`[data-ptab="${c.id}"]`);
        if (!btn) return;
        btn.classList.toggle('active', state.perfTab === c.id);
        const subEl = btn.querySelector('.perf-card-sub');
        if (subEl) {
          if (c.sub) {
            if (subEl.textContent !== c.sub) subEl.textContent = c.sub;
            subEl.style.display = '';
          } else {
            subEl.style.display = 'none';
          }
        }
        const valEl = btn.querySelector('.perf-card-val');
        if (valEl && valEl.textContent !== c.val) valEl.textContent = c.val;
      });
    }
    cards.forEach(c => drawLineCanvas($('mini-' + c.id), c.arr, cssVar(c.c), cssVar(c.f), { grid: false, mini: true, maxVal: c.maxVal || 100, secondArr: c.secondArr }));

    const axisTop = (label = `${winLabel}内的利用率 %`, max = '100%', maxKey = '') => `<div class="perf-axis-top"><span>${label}</span><span${maxKey ? ` data-pv="${maxKey}"` : ''}>${max}</span></div>`;
    const axisBottom = (left = winLabel, right = '0') => `<div class="perf-axis-bottom"><span>${left}</span><span>${right}</span></div>`;
    const pane = $('perfDetailPane');
    const prevPaneScroll = pane.scrollTop;
    const setPv = (k, v) => {
      const el = pane.querySelector(`[data-pv="${k}"]`);
      const s = String(v);
      if (el && el.textContent !== s) el.textContent = s;
    };
    const topo = hw.cpuTopology;
    if (state.perfTab === 'cpu') {
      const clusters = topo.clusters || [];
      const coreCount = (hw.corePercents || []).length || 1;
      const cpuCols = coreCount >= 24 ? 8 : (coreCount >= 12 ? 6 : (coreCount >= 6 ? 4 : Math.max(2, coreCount)));
      const baseSpeedTxt = `${Number(topo.BaseSpeedGhz ?? topo.baseSpeedGhz ?? 0).toFixed(2)} GHz`;
      const speedVal = hw.cpuCurrentSpeedGhz != null ? `${hw.cpuCurrentSpeedGhz.toFixed(2)} GHz` : baseSpeedTxt;
      const pwrVal = hw.cpuPowerWatts != null ? `${hw.cpuPowerWatts.toFixed(1)} W` : (hw.apuPowerWatts != null ? `${hw.apuPowerWatts} W` : '--');
      const sig = `cpu|${state.cpuView}|${coreCount}|${state.showCoreLabels ? 1 : 0}|${state.showCorePercent ? 1 : 0}|${winLabel}`;
      if (state._perfDetailSig !== sig) {
        state._perfDetailSig = sig;
        const legend = clusters.map((cl, i) => {
          const idxList = cl.logicalIndices || [];
          const rangeTxt = idxList.length >= 2 ? `${idxList[0]}–${idxList[idxList.length - 1]}` : `${idxList.length}`;
          return `<span><i class="ccd-dot" style="background:var(${i === 0 ? '--cpu-line' : '--mem-line'})"></i>${esc(cl.label)} · ${rangeTxt}</span>`;
        }).join('');
        const viewHtml = state.cpuView === 'grid'
          ? axisTop(`${winLabel}内的利用率 %`, '100%') +
            `<div class="cpu-grid" style="--cpu-cols:${cpuCols};">${hw.corePercents.map((v, i) => {
              const isC1 = clusters.length >= 2 && clusters[1].logicalIndices.includes(i);
              const lbl = `${isC1 ? 'C1·' : 'C0·'}${i}`;
              const pct = `${Math.round(v)}%`;
              const lblHtml = state.showCoreLabels ? `<span class="core-tile-lbl">${lbl}</span>` : '';
              const pctHtml = state.showCorePercent ? `<span class="core-tile-pct" data-core-pct="${i}">${pct}</span>` : '';
              return `<div class="core-tile" data-core-tile="${i}" title="${lbl} · ${pct}" style="--tile-accent:var(${isC1 ? '--mem-line' : '--cpu-line'});"><canvas id="coreCanvas-${i}"></canvas>${lblHtml}${pctHtml}</div>`;
            }).join('')}</div>` +
            axisBottom(winLabel, '0')
          : axisTop() + `<div class="big-canvas-box" style="--m-accent:var(--cpu-line);"><canvas id="bigPerfCanvas"></canvas></div>` + axisBottom();
        pane.innerHTML =
          `<div class="perf-head-row"><h2 class="perf-big-title">CPU</h2><span class="perf-hw-name">${esc(topo.modelName)}</span></div>` +
          `<div class="perf-sub-bar"><div class="ccd-legend">${legend}</div><button class="btn-ghost" id="btnToggleCpuView" type="button">${state.cpuView === 'grid' ? '总利用率' : '逻辑处理器'}</button></div>` +
          viewHtml +
          `<div class="perf-stats-cols"><div class="big-kv-grid">` +
            `<div><div class="big-kv-k">利用率</div><div class="big-kv-v" data-pv="cpuUtil">${hw.cpuTotalPercent.toFixed(1)}%</div></div>` +
            `<div><div class="big-kv-k" data-pv="cpuSpdLbl">${hw.cpuCurrentSpeedGhz != null ? '速度' : '基准速度'}</div><div class="big-kv-v" data-pv="cpuSpd">${speedVal}</div></div>` +
            `<div><div class="big-kv-k">温度</div><div class="big-kv-v" data-pv="cpuTemp">${hw.cpuTempC != null ? `${Math.round(hw.cpuTempC)}°C` : '--'}</div></div>` +
            `<div><div class="big-kv-k">进程</div><div class="big-kv-v" data-pv="cpuProcs">${hw.totalProcessCount}</div></div>` +
            `<div><div class="big-kv-k">线程</div><div class="big-kv-v" data-pv="cpuThreads">${hw.totalThreadCount}</div></div>` +
            `<div><div class="big-kv-k">句柄</div><div class="big-kv-v" data-pv="cpuHandles">${hw.totalHandleCount}</div></div>` +
            `<div><div class="big-kv-k">正常运行时间</div><div class="big-kv-v" style="font-size:16px;" data-pv="cpuUp">${esc(hw.uptimeText)}</div></div>` +
          `</div><div class="spec-list">` +
            `<div class="spec-row"><span>基准速度：</span><span data-pv="cpuBase">${baseSpeedTxt}</span></div>` +
            `<div class="spec-row"><span>插槽：</span><span data-pv="cpuSock">${topo.socketCount || 1}</span></div>` +
            `<div class="spec-row"><span>内核：</span><span>${topo.physicalCores}</span></div>` +
            `<div class="spec-row"><span>逻辑处理器：</span><span>${topo.logicalProcessors}</span></div>` +
            `<div class="spec-row"><span>虚拟化：</span><span>${topo.virtualizationEnabled ? '已启用' : '已禁用'}</span></div>` +
            `<div class="spec-row"><span>功耗：</span><span data-pv="cpuPwr">${pwrVal}</span></div>` +
            `<div class="spec-row"><span>L1 / L2 / L3：</span><span>${topo.l1CacheMb} / ${topo.l2CacheMb} / ${topo.l3CacheMb} MB</span></div>` +
            `<div class="spec-row"><span>拓扑：</span><span>${topo.isHybrid ? '大小核' : (topo.clusterCount >= 2 ? '双 CCD' : '单簇')}</span></div>` +
          `</div></div>`;
        $('btnToggleCpuView').onclick = () => { state.cpuView = state.cpuView === 'grid' ? 'overall' : 'grid'; saveUiPrefs(); renderPerformance(); };
      } else {
        setPv('cpuUtil', `${hw.cpuTotalPercent.toFixed(1)}%`);
        setPv('cpuSpdLbl', hw.cpuCurrentSpeedGhz != null ? '速度' : '基准速度');
        setPv('cpuSpd', speedVal);
        setPv('cpuTemp', hw.cpuTempC != null ? `${Math.round(hw.cpuTempC)}°C` : '--');
        setPv('cpuProcs', hw.totalProcessCount);
        setPv('cpuThreads', hw.totalThreadCount);
        setPv('cpuHandles', hw.totalHandleCount);
        setPv('cpuUp', hw.uptimeText);
        setPv('cpuSock', topo.socketCount || 1);
        setPv('cpuPwr', pwrVal);
        if (state.cpuView === 'grid' && state.showCorePercent) {
          hw.corePercents.forEach((v, i) => {
            const pEl = pane.querySelector(`[data-core-pct="${i}"]`);
            const txt = `${Math.round(v)}%`;
            if (pEl && pEl.textContent !== txt) pEl.textContent = txt;
          });
        }
      }
      if (state.cpuView === 'grid') {
        hw.corePercents.forEach((_, i) => {
          const isC1 = clusters.length >= 2 && clusters[1].logicalIndices.includes(i);
          drawLineCanvas($('coreCanvas-' + i), state.coreHistory[i] || [0, 0], cssVar(isC1 ? '--mem-line' : '--cpu-line'), cssVar(isC1 ? '--mem-fill' : '--cpu-fill'), { grid: true, hRows: 2, vCols: 4, mini: true });
        });
      } else {
        drawLineCanvas($('bigPerfCanvas'), cpuArr, cssVar('--cpu-line'), cssVar('--cpu-fill'), { grid: true, hRows: 4, vCols: 10 });
      }
    } else if (state.perfTab === 'mem') {
      const commitTxt = hw.memoryCommitLimitGb > 0 ? `${hw.memoryCommittedGb.toFixed(1)} / ${hw.memoryCommitLimitGb.toFixed(1)} GB` : '--';
      const cacheTxt = hw.memoryCachedGb > 0 ? `${hw.memoryCachedGb.toFixed(1)} GB` : '--';
      const pagedTxt = hw.memoryPagedPoolMb >= 1024 ? `${(hw.memoryPagedPoolMb / 1024).toFixed(1)} GB` : (hw.memoryPagedPoolMb > 0 ? `${Math.round(hw.memoryPagedPoolMb)} MB` : '--');
      const nonPagedTxt = hw.memoryNonPagedPoolMb >= 1024 ? `${(hw.memoryNonPagedPoolMb / 1024).toFixed(1)} GB` : (hw.memoryNonPagedPoolMb > 0 ? `${Math.round(hw.memoryNonPagedPoolMb)} MB` : '--');
      const memTitleRight = `${(hw.memoryInstalledGb > 0 ? hw.memoryInstalledGb : hw.memoryTotalGb).toFixed(0)} GB${hw.memoryType ? ' ' + hw.memoryType : ''}`;
      const memTot = Math.max(1, hw.memoryTotalGb || 1);
      const usedW = Math.max(0, Math.min(100, (hw.memoryUsedGb / memTot) * 100));
      const cachedW = Math.max(0, Math.min(100 - usedW, (Math.max(0, hw.memoryCachedGb || 0) / memTot) * 100));
      const freeW = Math.max(0, 100 - usedW - cachedW);
      const sig = `mem|${winLabel}`;
      if (state._perfDetailSig !== sig) {
        state._perfDetailSig = sig;
        pane.innerHTML =
          `<div class="perf-head-row"><h2 class="perf-big-title">内存</h2><span class="perf-hw-name" data-pv="memRight">${esc(memTitleRight)}</span></div>` +
          axisTop(`${winLabel}内的内存使用量`, `${hw.memoryTotalGb.toFixed(0)} GB`, 'memMax') +
          `<div class="big-canvas-box" style="--m-accent:var(--mem-line);"><canvas id="bigPerfCanvas"></canvas></div>` +
          axisBottom() +
          `<div class="mem-comp-wrap">` +
            `<div class="mem-comp-legend"><span>内存组合</span><span><i style="background:var(--mem-line);"></i>使用中 <b style="font-weight:500;" data-pv="memLegUsed">${hw.memoryUsedGb.toFixed(1)} GB</b></span><span><i style="background:color-mix(in srgb, var(--mem-line) 42%, transparent);"></i>已缓存 <b style="font-weight:500;" data-pv="memLegCache">${cacheTxt}</b></span><span><i style="background:var(--surface);border:1px solid var(--border-strong);"></i>可用 <b style="font-weight:500;" data-pv="memLegAvail">${hw.memoryAvailableGb.toFixed(1)} GB</b></span></div>` +
            `<div class="mem-comp-bar">` +
              `<div class="mem-comp-seg is-used" style="width:${usedW.toFixed(1)}%;" title="使用中：${hw.memoryUsedGb.toFixed(1)} GB"></div>` +
              `<div class="mem-comp-seg is-cached" style="width:${cachedW.toFixed(1)}%;" title="已缓存：${cacheTxt}"></div>` +
              `<div class="mem-comp-seg is-free" style="width:${freeW.toFixed(1)}%;" title="可用：${hw.memoryAvailableGb.toFixed(1)} GB"></div>` +
            `</div>` +
          `</div>` +
          `<div class="perf-stats-cols"><div class="big-kv-grid">` +
            `<div><div class="big-kv-k">使用中</div><div class="big-kv-v" data-pv="memUsed">${hw.memoryUsedGb.toFixed(1)} GB</div></div>` +
            `<div><div class="big-kv-k">可用</div><div class="big-kv-v" data-pv="memAvail">${hw.memoryAvailableGb.toFixed(1)} GB</div></div>` +
            `<div><div class="big-kv-k">已提交</div><div class="big-kv-v" style="font-size:16.5px;" data-pv="memCommit">${commitTxt}</div></div>` +
            `<div><div class="big-kv-k">已缓存</div><div class="big-kv-v" style="font-size:16.5px;" data-pv="memCache">${cacheTxt}</div></div>` +
            `<div><div class="big-kv-k">分页缓冲池</div><div class="big-kv-v" style="font-size:16.5px;" data-pv="memPaged">${pagedTxt}</div></div>` +
            `<div><div class="big-kv-k">非分页缓冲池</div><div class="big-kv-v" style="font-size:16.5px;" data-pv="memNonPaged">${nonPagedTxt}</div></div>` +
          `</div><div class="spec-list">` +
            `<div class="spec-row"><span>速度：</span><span data-pv="memSpd">${esc(hw.memorySpeedText || '--')}</span></div>` +
            `<div class="spec-row"><span>已使用的插槽：</span><span data-pv="memSlots">${esc(hw.memorySlotsText || '--')}</span></div>` +
            `<div class="spec-row"><span>外形规格：</span><span data-pv="memForm">${esc(hw.memoryFormFactor || '--')}</span></div>` +
            `<div class="spec-row"><span>为硬件保留的内存：</span><span data-pv="memHwRes">${hw.memoryHardwareReservedGb > 0 ? hw.memoryHardwareReservedGb.toFixed(1) + ' GB' : '--'}</span></div>` +
          `</div><div style="margin-left:auto;"><button class="btn-primary" id="btnTrimPerf" type="button">后台瘦身</button></div></div>`;
        $('btnTrimPerf').onclick = () => post({ action: 'trimAll' });
      } else {
        setPv('memRight', memTitleRight);
        setPv('memMax', `${hw.memoryTotalGb.toFixed(0)} GB`);
        setPv('memLegUsed', `${hw.memoryUsedGb.toFixed(1)} GB`);
        setPv('memLegCache', cacheTxt);
        setPv('memLegAvail', `${hw.memoryAvailableGb.toFixed(1)} GB`);
        setPv('memUsed', `${hw.memoryUsedGb.toFixed(1)} GB`);
        setPv('memAvail', `${hw.memoryAvailableGb.toFixed(1)} GB`);
        setPv('memCommit', commitTxt);
        setPv('memCache', cacheTxt);
        setPv('memPaged', pagedTxt);
        setPv('memNonPaged', nonPagedTxt);
        setPv('memSpd', hw.memorySpeedText || '--');
        setPv('memSlots', hw.memorySlotsText || '--');
        setPv('memForm', hw.memoryFormFactor || '--');
        setPv('memHwRes', hw.memoryHardwareReservedGb > 0 ? `${hw.memoryHardwareReservedGb.toFixed(1)} GB` : '--');
        const su = pane.querySelector('.mem-comp-seg.is-used'); if (su) su.style.width = `${usedW.toFixed(1)}%`;
        const sc = pane.querySelector('.mem-comp-seg.is-cached'); if (sc) sc.style.width = `${cachedW.toFixed(1)}%`;
        const sf = pane.querySelector('.mem-comp-seg.is-free'); if (sf) sf.style.width = `${freeW.toFixed(1)}%`;
      }
      drawLineCanvas($('bigPerfCanvas'), memArr, cssVar('--mem-line'), cssVar('--mem-fill'), { grid: true, hRows: 4, vCols: 10 });
    } else if (state.perfTab === 'disk' || state.perfTab.startsWith('disk-')) {
      const di = state.perfTab.startsWith('disk-') ? Number(state.perfTab.split('-')[1]) : -1;
      const dObj = di >= 0 && Array.isArray(hw.disks) ? hw.disks[di] : (Array.isArray(hw.disks) && hw.disks.length > 0 ? hw.disks[0] : null);
      const dTitle = dObj ? dObj.label : '磁盘';
      const dSub = (dObj && dObj.modelName) ? dObj.modelName : (dObj ? dObj.instanceName : '全部物理磁盘');
      const dAct = dObj ? dObj.activePercent : hw.diskActivePercent;
      const dRead = dObj ? dObj.readMbPerSec : hw.diskReadMbPerSec;
      const dWrite = dObj ? dObj.writeMbPerSec : hw.diskWriteMbPerSec;
      const dResp = dObj ? dObj.avgResponseMs : (hw.diskAvgResponseMs || 0);
      const dTemp = (dObj && dObj.temperatureC) ? dObj.temperatureC : hw.diskTempC;
      const dKey = dObj ? (dObj.instanceName || dObj.label || String(di)) : '';
      const dRateHist = dKey && state.diskRateHistory[dKey] ? state.diskRateHistory[dKey] : null;
      const dReadSeries = dRateHist ? dRateHist.read : diskReadArr;
      const dWriteSeries = dRateHist ? dRateHist.write : diskWriteArr;
      const dRateMax = niceCeil(Math.max(...dReadSeries, ...dWriteSeries, 0.5), 0.5);
      const dSeries = dObj && di >= 0 ? sliceWindow(recent.map(h => (Array.isArray(h.diskPercents) && h.diskPercents[di] != null) ? h.diskPercents[di] : 0), PERF_WINDOW_POINTS) : diskArr;
      const sig = `disk|${di}|${winLabel}`;
      if (state._perfDetailSig !== sig) {
        state._perfDetailSig = sig;
        pane.innerHTML =
          `<div class="perf-head-row"><h2 class="perf-big-title" data-pv="diskTitle">${esc(dTitle)}</h2><span class="perf-hw-name" data-pv="diskSub">${esc(dSub)}</span></div>` +
          axisTop(`活动时间`, '100%') +
          `<div class="big-canvas-box" style="--m-accent:var(--disk-line);"><canvas id="bigPerfCanvas"></canvas></div>` +
          axisBottom() +
          axisTop(`磁盘传输速率（实线读 / 虚线写）`, fmtDiskSpeed(dRateMax), 'diskRateMax') +
          `<div class="sub-canvas-box" style="--m-accent:var(--disk-line);"><canvas id="diskRateCanvas"></canvas></div>` +
          `<div class="perf-stats-cols"><div class="big-kv-grid">` +
            `<div><div class="big-kv-k">活动时间</div><div class="big-kv-v" data-pv="diskAct">${hw.diskSampleValid === false ? '—' : (dAct || 0).toFixed(0) + '%'}</div></div>` +
            `<div><div class="big-kv-k">平均响应时间</div><div class="big-kv-v" style="font-size:16.5px;" data-pv="diskResp">${dResp > 0 ? dResp.toFixed(1) + ' 毫秒' : '--'}</div></div>` +
            `<div><div class="big-kv-k">温度</div><div class="big-kv-v" data-pv="diskTemp">${dTemp ? Math.round(dTemp) + '°C' : '--'}</div></div>` +
            `<div><div class="big-kv-k">读取速度</div><div class="big-kv-v" style="font-size:16.5px;" data-pv="diskRead">${fmtDiskSpeed(dRead)}</div></div>` +
            `<div><div class="big-kv-k">写入速度</div><div class="big-kv-v" style="font-size:16.5px;" data-pv="diskWrite">${fmtDiskSpeed(dWrite)}</div></div>` +
          `</div><div class="spec-list">` +
            `<div class="spec-row"><span>容量：</span><span data-pv="diskCap">${fmtCapacity(dObj ? dObj.capacityGb : 0)}</span></div>` +
            `<div class="spec-row"><span>系统磁盘：</span><span data-pv="diskSys">${dObj ? (dObj.isSystemDisk ? '是' : '否') : '--'}</span></div>` +
            `<div class="spec-row"><span>页面文件：</span><span data-pv="diskPf">${dObj ? (dObj.hasPageFile ? '是' : '否') : '--'}</span></div>` +
            `<div class="spec-row"><span>类型：</span><span data-pv="diskType">${esc((dObj && dObj.mediaType) ? dObj.mediaType : '--')}</span></div>` +
          `</div></div>`;
      } else {
        setPv('diskTitle', dTitle);
        setPv('diskSub', dSub);
        setPv('diskRateMax', fmtDiskSpeed(dRateMax));
        setPv('diskAct', `${hw.diskSampleValid === false ? '—' : (dAct || 0).toFixed(0) + '%'}`);
        setPv('diskResp', dResp > 0 ? `${dResp.toFixed(1)} 毫秒` : '--');
        setPv('diskTemp', dTemp ? `${Math.round(dTemp)}°C` : '--');
        setPv('diskRead', fmtDiskSpeed(dRead));
        setPv('diskWrite', fmtDiskSpeed(dWrite));
        setPv('diskCap', fmtCapacity(dObj ? dObj.capacityGb : 0));
        setPv('diskSys', dObj ? (dObj.isSystemDisk ? '是' : '否') : '--');
        setPv('diskPf', dObj ? (dObj.hasPageFile ? '是' : '否') : '--');
        setPv('diskType', (dObj && dObj.mediaType) ? dObj.mediaType : '--');
      }
      drawLineCanvas($('bigPerfCanvas'), dSeries, cssVar('--disk-line'), cssVar('--disk-fill'), { grid: true, hRows: 4, vCols: 10 });
      drawLineCanvas($('diskRateCanvas'), dReadSeries, cssVar('--disk-line'), cssVar('--disk-fill'), { grid: true, hRows: 2, vCols: 10, maxVal: dRateMax, secondArr: dWriteSeries, secondStroke: cssVar('--disk-line') });
    } else if (state.perfTab === 'net') {
      const sig = `net|${winLabel}`;
      if (state._perfDetailSig !== sig) {
        state._perfDetailSig = sig;
        pane.innerHTML =
          `<div class="perf-head-row"><h2 class="perf-big-title" data-pv="netTitle">${esc(hw.netAdapterName)}</h2><span class="perf-hw-name" data-pv="netDesc">${esc(hw.netDescription || hw.netLinkSpeed)}</span></div>` +
          axisTop(`吞吐量（实线接收 / 虚线发送）`, fmtNetRate(netMaxMbps), 'netMax') +
          `<div class="big-canvas-box" style="--m-accent:var(--net-line);"><canvas id="bigPerfCanvas"></canvas></div>` +
          axisBottom() +
          `<div class="perf-stats-cols"><div class="big-kv-grid">` +
            `<div><div class="big-kv-k">发送</div><div class="big-kv-v" style="font-size:17px;" data-pv="netSend">${fmtNetRate(hw.netSendMbps)}</div></div>` +
            `<div><div class="big-kv-k">接收</div><div class="big-kv-v" style="font-size:17px;" data-pv="netRecv">${fmtNetRate(hw.netRecvMbps)}</div></div>` +
            `<div><div class="big-kv-k">链路速度</div><div class="big-kv-v" style="font-size:17px;" data-pv="netSpd">${esc(hw.netLinkSpeed)}</div></div>` +
          `</div><div class="spec-list">` +
            `<div class="spec-row"><span>适配器名称：</span><span data-pv="netAdp">${esc(hw.netAdapterName)}</span></div>` +
            `<div class="spec-row"><span>连接类型：</span><span data-pv="netConn">${esc(hw.netConnectionType || '--')}</span></div>` +
            `<div class="spec-row"><span>IPv4 地址：</span><span data-pv="netV4">${esc(hw.netIpv4 || '--')}</span></div>` +
            `<div class="spec-row"><span>IPv6 地址：</span><span data-pv="netV6">${esc(hw.netIpv6 || '--')}</span></div>` +
          `</div></div>`;
      } else {
        setPv('netTitle', hw.netAdapterName);
        setPv('netDesc', hw.netDescription || hw.netLinkSpeed);
        setPv('netMax', fmtNetRate(netMaxMbps));
        setPv('netSend', fmtNetRate(hw.netSendMbps));
        setPv('netRecv', fmtNetRate(hw.netRecvMbps));
        setPv('netSpd', hw.netLinkSpeed);
        setPv('netAdp', hw.netAdapterName);
        setPv('netConn', hw.netConnectionType || '--');
        setPv('netV4', hw.netIpv4 || '--');
        setPv('netV6', hw.netIpv6 || '--');
      }
      drawLineCanvas($('bigPerfCanvas'), netRecvArr, cssVar('--net-line'), cssVar('--net-fill'), { grid: true, hRows: 4, vCols: 10, maxVal: netMaxMbps, secondArr: netSendArr, secondStroke: cssVar('--net-line') });
    } else if (state.perfTab === 'npu') {
      const npuShTxt = hw.npuSharedTotalGb > 0 ? `${(hw.npuSharedUsedGb || 0).toFixed(1)} / ${hw.npuSharedTotalGb.toFixed(0)} GB` : '--';
      const sig = `npu|${winLabel}`;
      if (state._perfDetailSig !== sig) {
        state._perfDetailSig = sig;
        pane.innerHTML =
          `<div class="perf-head-row"><h2 class="perf-big-title">NPU 0</h2><span class="perf-hw-name" data-pv="npuName">${esc(hw.npuName)}</span></div>` +
          axisTop() +
          `<div class="big-canvas-box" style="--m-accent:var(--npu-line);"><canvas id="bigPerfCanvas"></canvas></div>` +
          axisBottom() +
          `<div class="perf-stats-cols"><div class="big-kv-grid">` +
            `<div><div class="big-kv-k">利用率</div><div class="big-kv-v" data-pv="npuUtil">${hw.npuPercent.toFixed(1)}%</div></div>` +
            `<div><div class="big-kv-k">共享内存</div><div class="big-kv-v" style="font-size:16.5px;" data-pv="npuSh">${npuShTxt}</div></div>` +
          `</div><div class="spec-list">` +
            `<div class="spec-row"><span>驱动版本：</span><span>${esc(hw.npuDriverVersion || '--')}</span></div>` +
            `<div class="spec-row"><span>驱动日期：</span><span>${esc(hw.npuDriverDate || '--')}</span></div>` +
            `<div class="spec-row"><span>物理位置：</span><span>${esc(hw.npuLocation || '--')}</span></div>` +
          `</div></div>`;
      } else {
        setPv('npuName', hw.npuName);
        setPv('npuUtil', `${hw.npuPercent.toFixed(1)}%`);
        setPv('npuSh', npuShTxt);
      }
      drawLineCanvas($('bigPerfCanvas'), npuArr, cssVar('--npu-line'), cssVar('--npu-fill'), { grid: true, hRows: 4, vCols: 10 });
    } else if (state.perfTab === 'stutter') {
      const spikes = state.snap.spikes || [];
      const sig = `stutter|${spikes.length}|${spikes.map(s => s.id).join(',')}|${winLabel}`;
      if (state._perfDetailSig !== sig) {
        state._perfDetailSig = sig;
        const fpsBadge = `<span class="badge b-blue" data-pv="spFps" style="${hw.currentFps > 0 ? '' : 'display:none;'}">${hw.currentFps > 0 ? Math.round(hw.currentFps) + ' FPS' : ''}</span>`;
        pane.innerHTML = `<div class="perf-head-row"><h2 class="perf-big-title">${icoSpikeSvg}负载波峰回放</h2>${fpsBadge}</div>${axisTop(`${winLabel}内的 CPU 波动 %`)}<div class="big-canvas-box" style="--m-accent:var(--danger);"><canvas id="bigPerfCanvas"></canvas></div>${axisBottom()}` +
          (spikes.length ? spikes.slice().reverse().map(sp =>
            `<div class="suspect-banner"><div><strong>${esc(sp.title)}</strong> <span class="badge b-red">${esc(sp.dropLabel)}</span><div class="muted">${esc(sp.timeLabel)} · ${esc(sp.detail)}</div></div><button class="btn-primary" type="button" data-sp-exe="${esc(sp.targetExeName)}" data-sp-pid="${sp.targetPid}">去核心规则</button></div>`
          ).join('') : '<div class="card"><div class="muted">近 15 分钟暂无高负载波峰</div></div>');
        pane.querySelectorAll('[data-sp-exe]').forEach(b => b.onclick = () => jumpToRule(Number(b.dataset.spPid), b.dataset.spExe));
      } else {
        const fpsEl = pane.querySelector('[data-pv="spFps"]');
        if (fpsEl) {
          fpsEl.style.display = hw.currentFps > 0 ? '' : 'none';
          if (hw.currentFps > 0) fpsEl.textContent = `${Math.round(hw.currentFps)} FPS`;
        }
      }
      drawLineCanvas($('bigPerfCanvas'), cpuArr, cssVar('--danger'), cssVar('--danger-soft'), { grid: true, hRows: 4, vCols: 10 });
    } else {
      const gi = state.perfTab.startsWith('gpu-') ? Number(state.perfTab.split('-')[1]) : 0;
      const g = (hw.gpus || [])[gi];
      if (g) {
        const dedText = g.sampleValid === false ? '—' : g.dedicatedTotalMb > 0 ? `${fmtMem(g.dedicatedUsedMb || 0)} / ${fmtMem(g.dedicatedTotalMb)}` : fmtMem(g.dedicatedUsedMb || 0);
        const sharedText = g.sharedTotalMb > 0 ? `${fmtMem(g.sharedUsedMb || 0)} / ${fmtMem(g.sharedTotalMb)}` : fmtMem(g.sharedUsedMb || 0);
        const totalGpuMemMb = (g.dedicatedTotalMb || 0) + (g.sharedTotalMb || 0);
        const usedGpuMemMb = (g.dedicatedUsedMb || 0) + (g.sharedUsedMb || 0);
        const totalGpuMemTxt = totalGpuMemMb > 0 ? `${fmtMem(usedGpuMemMb)} / ${fmtMem(totalGpuMemMb)}` : '--';
        const clkTxt = (g.coreClockMhz != null || g.memClockMhz != null) ? `${g.coreClockMhz ?? '--'} / ${g.memClockMhz ?? '--'} MHz` : '--';
        const accentVar = gi === 0 ? '--gpu-line' : '--igpu-line';
        const fillVar = gi === 0 ? '--gpu-fill' : '--igpu-fill';
        const gKey = g.luid || g.pciLocation || `${g.name || 'gpu'}#${gi}`;
        const eh = state.gpuEngineHistory[gKey] || { e3d: [0, 0], ecopy: [0, 0], edec: [0, 0], eenc: [0, 0] };
        const sig = `gpu|${gi}|${state.gpuView}|${winLabel}`;
        if (state._perfDetailSig !== sig) {
          state._perfDetailSig = sig;
          const gpuGraphHtml = state.gpuView === 'engines'
            ? `<div class="gpu-eng-grid">` +
                `<div class="gpu-eng-tile" style="--m-accent:var(${accentVar});"><canvas id="gpuEng3d"></canvas><span class="gpu-eng-lbl">3D</span><span class="gpu-eng-pct" data-pv="ge3d">${(g.engine3dPercent || 0).toFixed(0)}%</span></div>` +
                `<div class="gpu-eng-tile" style="--m-accent:var(${accentVar});"><canvas id="gpuEngCopy"></canvas><span class="gpu-eng-lbl">Copy</span><span class="gpu-eng-pct" data-pv="geCopy">${(g.engineCopyPercent || 0).toFixed(0)}%</span></div>` +
                `<div class="gpu-eng-tile" style="--m-accent:var(${accentVar});"><canvas id="gpuEngDec"></canvas><span class="gpu-eng-lbl">视频解码</span><span class="gpu-eng-pct" data-pv="geDec">${(g.engineVideoDecodePercent || 0).toFixed(0)}%</span></div>` +
                `<div class="gpu-eng-tile" style="--m-accent:var(${accentVar});"><canvas id="gpuEngEnc"></canvas><span class="gpu-eng-lbl">视频编码</span><span class="gpu-eng-pct" data-pv="geEnc">${(g.engineVideoEncodePercent || 0).toFixed(0)}%</span></div>` +
              `</div>`
            : `<div class="big-canvas-box" style="--m-accent:var(${accentVar});"><canvas id="bigPerfCanvas"></canvas></div>`;
          pane.innerHTML =
            `<div class="perf-head-row"><h2 class="perf-big-title">GPU ${gi}</h2><span class="perf-hw-name">${esc(g.name)}</span></div>` +
            `<div class="perf-sub-bar"><span>${winLabel}内的引擎利用率 %</span><button class="btn-ghost" id="btnToggleGpuView" type="button">${state.gpuView === 'engines' ? '总利用率' : '四引擎分图'}</button></div>` +
            gpuGraphHtml +
            `<div class="gpu-mem-charts">` +
              `<div class="gpu-mem-chart-card">${axisTop('专用 GPU 内存利用率', g.dedicatedTotalMb > 0 ? fmtMem(g.dedicatedTotalMb) : '--')}<div class="sub-canvas-box" style="--m-accent:var(${accentVar});"><canvas id="gpuDedMemCanvas"></canvas></div></div>` +
              `<div class="gpu-mem-chart-card">${axisTop('共享 GPU 内存利用率', g.sharedTotalMb > 0 ? fmtMem(g.sharedTotalMb) : '--')}<div class="sub-canvas-box" style="--m-accent:var(${accentVar});"><canvas id="gpuShMemCanvas"></canvas></div></div>` +
            `</div>` +
            `<div class="perf-stats-cols"><div class="big-kv-grid">` +
              `<div><div class="big-kv-k">利用率</div><div class="big-kv-v" data-pv="gpuUtil">${g.sampleValid === false ? '—' : (g.utilizationPercent || 0).toFixed(0) + '%'}</div></div>` +
              `<div><div class="big-kv-k">专用 GPU 内存</div><div class="big-kv-v" style="font-size:16px;" data-pv="gpuDed">${dedText}</div></div>` +
              `<div><div class="big-kv-k">共享 GPU 内存</div><div class="big-kv-v" style="font-size:16px;" data-pv="gpuSh">${sharedText}</div></div>` +
              `<div><div class="big-kv-k">GPU 内存</div><div class="big-kv-v" style="font-size:16px;" data-pv="gpuTot">${totalGpuMemTxt}</div></div>` +
              `<div><div class="big-kv-k">温度</div><div class="big-kv-v" data-pv="gpuTemp">${g.temperatureC != null ? Math.round(g.temperatureC) + '°C' : '--'}</div></div>` +
              `<div><div class="big-kv-k">功耗</div><div class="big-kv-v" data-pv="gpuPwr">${g.powerWatts != null ? g.powerWatts.toFixed(1) + ' W' : '--'}</div></div>` +
            `</div><div class="spec-list">` +
              `<div class="spec-row"><span>类型：</span><span>${esc(g.kind)}</span></div>` +
              `<div class="spec-row"><span>核心 / 显存频率：</span><span data-pv="gpuClk">${esc(clkTxt)}</span></div>` +
              `<div class="spec-row"><span>驱动程序版本：</span><span>${esc(g.driverVersion || '--')}</span></div>` +
              `<div class="spec-row"><span>驱动程序日期：</span><span>${esc(g.driverDate || '--')}</span></div>` +
              `<div class="spec-row"><span>物理位置：</span><span>${esc(g.pciLocation || '--')}</span></div>` +
            `</div></div>`;
          $('btnToggleGpuView').onclick = () => { state.gpuView = state.gpuView === 'engines' ? 'overall' : 'engines'; saveUiPrefs(); renderPerformance(); };
        } else {
          setPv('ge3d', `${(g.engine3dPercent || 0).toFixed(0)}%`);
          setPv('geCopy', `${(g.engineCopyPercent || 0).toFixed(0)}%`);
          setPv('geDec', `${(g.engineVideoDecodePercent || 0).toFixed(0)}%`);
          setPv('geEnc', `${(g.engineVideoEncodePercent || 0).toFixed(0)}%`);
          setPv('gpuUtil', `${g.sampleValid === false ? '—' : (g.utilizationPercent || 0).toFixed(0) + '%'}`);
          setPv('gpuDed', dedText);
          setPv('gpuSh', sharedText);
          setPv('gpuTot', totalGpuMemTxt);
          setPv('gpuTemp', g.temperatureC != null ? `${Math.round(g.temperatureC)}°C` : '--');
          setPv('gpuPwr', g.powerWatts != null ? `${g.powerWatts.toFixed(1)} W` : '--');
          setPv('gpuClk', clkTxt);
        }
        if (state.gpuView === 'engines') {
          drawLineCanvas($('gpuEng3d'), eh.e3d, cssVar(accentVar), cssVar(fillVar), { grid: true, hRows: 2, vCols: 5 });
          drawLineCanvas($('gpuEngCopy'), eh.ecopy, cssVar(accentVar), cssVar(fillVar), { grid: true, hRows: 2, vCols: 5 });
          drawLineCanvas($('gpuEngDec'), eh.edec, cssVar(accentVar), cssVar(fillVar), { grid: true, hRows: 2, vCols: 5 });
          drawLineCanvas($('gpuEngEnc'), eh.eenc, cssVar(accentVar), cssVar(fillVar), { grid: true, hRows: 2, vCols: 5 });
        } else {
          drawLineCanvas($('bigPerfCanvas'), gpuSeries[gi], cssVar(accentVar), cssVar(fillVar), { grid: true, hRows: 4, vCols: 10 });
        }
        drawLineCanvas($('gpuDedMemCanvas'), gpuDedSeries[gi], cssVar(accentVar), cssVar(fillVar), { grid: true, hRows: 2, vCols: 5, maxVal: Math.max(1, g.dedicatedTotalMb || 100) });
        drawLineCanvas($('gpuShMemCanvas'), gpuShSeries[gi], cssVar(accentVar), cssVar(fillVar), { grid: true, hRows: 2, vCols: 5, maxVal: Math.max(1, g.sharedTotalMb || 100) });
      }
    }
    pane.scrollTop = prevPaneScroll;
  }

  function getDetailVal(p, key) {
    switch (key) {
      case 'cpuInt': return p.frozen ? '00' : String(Math.round(p.cpuPercent)).padStart(2, '0');
      case 'workingSetKb': return Math.round(p.workingSetMb * 1024).toLocaleString() + ' K';
      case 'memActiveKb': return Math.round(p.memoryMb * 1024).toLocaleString() + ' K';
      case 'privateCommitKb': return Math.round(p.privateCommitMb * 1024).toLocaleString() + ' K';
      case 'gpuPct': return p.gpuSampleValid === false ? '—' : (p.gpuPercent || 0).toFixed(1) + '%';
      case 'gpuEngine': return p.gpuEngine || '—';
      case 'vramDed': return fmtMem(p.vramMb || 0);
      case 'vramShared': return fmtMem(p.sharedVramMb || 0);
      case 'ioReadBytes': return fmtBytes(p.ioReadBytes);
      case 'ioWriteBytes': return fmtBytes(p.ioWriteBytes);
      case 'ioOtherBytes': return fmtBytes(p.ioOtherBytes);
      case 'powerThrottle': return p.ecoMode ? '已启用' : '已禁用';
      default: return p[key] ?? '—';
    }
  }

  function openDetailColMenu(ev, key) {
    ev.preventDefault(); ev.stopPropagation(); closeAllMenus();
    state.contextDetailCol = key;
    const menu = $('detailColMenu');
    menu.innerHTML =
      `<button class="ctx-item" type="button" ${!key ? 'disabled' : ''} data-dact="hide">隐藏列</button>` +
      `<button class="ctx-item" type="button" data-dact="select">选择列...</button>` +
      '<div class="ctx-sep"></div>' +
      `<button class="ctx-item" type="button" data-dact="reset">重置列宽与顺序</button>`;
    menu.style.left = Math.min(window.innerWidth - 180, ev.clientX) + 'px';
    menu.style.top = Math.min(window.innerHeight - 140, ev.clientY) + 'px';
    menu.classList.add('open');
    menu.querySelector('[data-dact="hide"]').onclick = () => {
      closeAllMenus();
      if (!state.contextDetailCol) return;
      state.detailCols = state.detailCols.filter(k => k !== state.contextDetailCol);
      saveUiPrefs();
      renderDetails();
    };
    menu.querySelector('[data-dact="select"]').onclick = () => { closeAllMenus(); openSelectColsModal(); };
    menu.querySelector('[data-dact="reset"]').onclick = () => {
      closeAllMenus();
      state.detailCols = detailColDefs.filter(c => c.def).map(c => c.key);
      state.detailColWidths = {};
      saveUiPrefs();
      renderDetails();
      toast('已重置详细信息列宽与顺序');
    };
  }

  function openStartupColMenu(ev) {
    ev.preventDefault(); ev.stopPropagation(); closeAllMenus();
    const menu = $('startupColMenu');
    menu.innerHTML = startupColDefs.map(c => {
      const on = state.startupCols.includes(c.key);
      return `<button class="ctx-item" type="button" data-scol="${c.key}"><span><span class="ctx-check">${on ? '✓' : ''}</span>${esc(c.label)}</span></button>`;
    }).join('') +
      '<div class="ctx-sep"></div>' +
      `<button class="ctx-item" type="button" data-sreset="1"><span>重置列宽与顺序</span></button>`;
    menu.style.left = Math.min(window.innerWidth - 190, ev.clientX) + 'px';
    menu.style.top = Math.min(window.innerHeight - 200, Math.max(10, ev.clientY)) + 'px';
    menu.classList.add('open');
    menu.querySelectorAll('[data-scol]').forEach(btn => btn.onclick = (e) => {
      e.stopPropagation();
      const k = btn.dataset.scol;
      if (state.startupCols.includes(k)) state.startupCols = state.startupCols.filter(x => x !== k);
      else state.startupCols.push(k);
      saveUiPrefs();
      renderStartup();
      openStartupColMenu({ preventDefault(){}, stopPropagation(){}, clientX: parseInt(menu.style.left)||260, clientY: parseInt(menu.style.top)||100 });
    });
    menu.querySelector('[data-sreset]').onclick = () => {
      closeAllMenus();
      state.startupCols = startupColDefs.filter(c => c.def).map(c => c.key);
      state.startupColWidths = {};
      saveUiPrefs();
      renderStartup();
      toast('已重置启动项列宽与顺序');
    };
  }

  function openSelectColsModal() {
    $('selectColsList').innerHTML = detailColDefs.map(c =>
      `<label class="col-chk-row"><input type="checkbox" data-col-key="${c.key}"${state.detailCols.includes(c.key) ? ' checked' : ''}><span>${esc(c.label)}</span></label>`
    ).join('');
    openScopedModal('selectColsModal');
  }

  function renderDetails() {
    if (!state.snap) return;
    const visCols = getOrderedCols(detailColDefs, state.detailCols);
    const detailTable = $('detailTable');
    const detailScroll = detailTable.closest('.table-scroll');
    const prevScrollTop = detailScroll ? detailScroll.scrollTop : 0;
    const prevScrollLeft = detailScroll ? detailScroll.scrollLeft : 0;

    const thead = $('detailThead');
    const detailHeadSig = `${state.detailSortKey}|${state.detailSortDir}|${visCols.map(c => c.key).join(',')}`;
    if (state._detailHeadSig !== detailHeadSig) {
      state._detailHeadSig = detailHeadSig;
      thead.innerHTML = `<tr><th class="sortable${state.detailSortKey === 'exeName' ? ' is-sorted' : ''}" data-col-key="exeName" data-sort-key="exeName" data-col-label="名称"><span class="th-inner">名称${state.detailSortKey === 'exeName' ? `<span class="th-arrow is-right">${state.detailSortDir === 'desc' ? '⌄' : '⌃'}</span>` : ''}</span></th>` +
        visCols.map(c => {
          const isS = state.detailSortKey === c.key;
          const alignRight = !!c.num;
          const arr = isS ? `<span class="th-arrow${alignRight ? '' : ' is-right'}">${state.detailSortDir === 'desc' ? '⌄' : '⌃'}</span>` : '';
          return `<th class="sortable${alignRight ? ' num-th' : ''}${isS ? ' is-sorted' : ''}" data-col-key="${c.key}" data-sort-key="${c.key}" data-draggable="1" data-col-label="${esc(c.label)}"><span class="th-inner">${alignRight ? arr + esc(c.label) : esc(c.label) + arr}</span></th>`;
        }).join('') + '</tr>';

      wireTableHeaderInteractions(detailTable, thead, {
        nameKey: 'exeName',
        nameDefW: 210,
        visCols,
        widthMap: state.detailColWidths,
        orderArr: state.detailCols,
        onReorder: (next) => { state.detailCols = next; state._detailHeadSig = ''; saveUiPrefs(); renderDetails(); },
        onSort: (sk) => {
          if (state.detailSortKey === sk) state.detailSortDir = state.detailSortDir === 'desc' ? 'asc' : 'desc';
          else { state.detailSortKey = sk; state.detailSortDir = sk === 'exeName' ? 'asc' : 'desc'; }
          saveUiPrefs();
          renderDetails();
        },
        onHeaderCtx: (ev) => {
          const th = ev.target.closest('th');
          const k = th && th.dataset.colKey && th.dataset.colKey !== 'exeName' ? th.dataset.colKey : null;
          openDetailColMenu(ev, k);
        }
      });
    }

    const q = $('globalSearch').value.trim().toLowerCase();
    const list = state.snap.processes.filter(p => !q || p.exeName.toLowerCase().includes(q) || p.name.toLowerCase().includes(q) || String(p.pid).includes(q)).slice();
    const mul = state.detailSortDir === 'desc' ? -1 : 1;
    const mapSortProp = (k) => {
      if (k === 'cpuInt') return 'cpuPercent';
      if (k === 'workingSetKb') return 'workingSetMb';
      if (k === 'memActiveKb') return 'memoryMb';
      if (k === 'privateCommitKb') return 'privateCommitMb';
      if (k === 'gpuPct') return 'gpuPercent';
      if (k === 'vramDed') return 'vramMb';
      if (k === 'vramShared') return 'sharedVramMb';
      return k;
    };
    const prop = mapSortProp(state.detailSortKey);
    list.sort((a, b) => {
      if (prop === 'exeName' || typeof a[prop] === 'string') return String(a[prop] || '').localeCompare(String(b[prop] || '')) * mul;
      return ((Number(a[prop]) || 0) - (Number(b[prop]) || 0)) * mul;
    });

    const tbody = $('detailTbody');
    ensureDetailTbodyDelegation(tbody);
    const detailItems = pageRows(tbody, list, renderDetails).map(p => ({
      key: `d:${p.pid}`,
      cls: p.pid === state.selectedPid ? 'is-selected' : '',
      pid: p.pid,
      typeGrp: null,
      cells: [
        { cls: '', html: `<div class="cell-name-inner">${renderProcIcon(p)}<span class="proc-title">${esc(p.exeName)}</span></div>` },
        ...visCols.map(c => ({ cls: c.num ? 'num' : '', txt: String(getDetailVal(p, c.key)) }))
      ]
    }));
    syncTableRows(tbody, detailItems, visCols.length + 1);
    if (detailScroll) {
      detailScroll.scrollTop = prevScrollTop;
      detailScroll.scrollLeft = prevScrollLeft;
    }
    const sel = getSelectedProc();
    $('detailSelected').textContent = sel ? `已选：${sel.exeName} · PID ${sel.pid}` : '未选中映像';
    $('detailCount').textContent = `共 ${list.length} 个映像`;
  }

  function renderStartup() {
    const visCols = getOrderedCols(startupColDefs, state.startupCols);
    const stTable = $('startupTable');
    const stScroll = stTable.closest('.table-scroll');
    const prevScrollTop = stScroll ? stScroll.scrollTop : 0;
    const prevScrollLeft = stScroll ? stScroll.scrollLeft : 0;

    const thead = $('startupThead');
    const startupHeadSig = `${state.startupSortKey}|${state.startupSortDir}|${visCols.map(c => c.key).join(',')}`;
    if (state._startupHeadSig !== startupHeadSig) {
      state._startupHeadSig = startupHeadSig;
      thead.innerHTML = '<tr>' +
        `<th class="sortable${state.startupSortKey === 'name' ? ' is-sorted' : ''}" data-col-key="name" data-sort-key="name" data-col-label="名称"><span class="th-inner">名称${state.startupSortKey === 'name' ? `<span class="th-arrow is-right">${state.startupSortDir === 'desc' ? '⌄' : '⌃'}</span>` : ''}</span></th>` +
        visCols.map(c => {
          const isS = state.startupSortKey === c.key;
          const arr = isS ? `<span class="th-arrow is-right">${state.startupSortDir === 'desc' ? '⌄' : '⌃'}</span>` : '';
          const sortable = c.key !== 'tip';
          const alignCls = c.center ? ' center-th' : '';
          return `<th class="${sortable ? 'sortable' : ''}${alignCls}${isS ? ' is-sorted' : ''}" data-col-key="${c.key}"${sortable ? ` data-sort-key="${c.key}"` : ''} data-draggable="1" data-col-label="${esc(c.label)}"><span class="th-inner">${esc(c.label)}${arr}</span></th>`;
        }).join('') + '</tr>';

      wireTableHeaderInteractions(stTable, thead, {
        nameKey: 'name',
        nameDefW: 240,
        visCols,
        widthMap: state.startupColWidths,
        orderArr: state.startupCols,
        onReorder: (next) => { state.startupCols = next; state._startupHeadSig = ''; saveUiPrefs(); renderStartup(); },
        onSort: (k) => {
          if (state.startupSortKey === k) state.startupSortDir = state.startupSortDir === 'desc' ? 'asc' : 'desc';
          else { state.startupSortKey = k; state.startupSortDir = (k === 'name' || k === 'publisher') ? 'asc' : 'desc'; }
          saveUiPrefs();
          renderStartup();
        },
        onHeaderCtx: openStartupColMenu
      });
    }

    const q = $('globalSearch').value.trim().toLowerCase();
    const mul = state.startupSortDir === 'desc' ? -1 : 1;
    const list = state.startupItems.filter(x => !q || x.name.toLowerCase().includes(q) || x.publisher.toLowerCase().includes(q)).slice()
      .sort((a, b) => (state.startupSortKey === 'name' || state.startupSortKey === 'publisher')
        ? String(a[state.startupSortKey]).localeCompare(String(b[state.startupSortKey])) * mul
        : (Number(a[state.startupSortKey]) - Number(b[state.startupSortKey])) * mul);

    const tbody = $('startupTbody');
    tbody.innerHTML = list.map(x => {
      const imp = x.impact === '高' ? 'b-red' : (x.impact === '中' ? 'b-warn' : (x.impact === '低' ? 'b-blue' : 'b-muted'));
      const cells = visCols.map(c => {
        if (c.key === 'publisher') return `<td style="color:var(--text-secondary);">${esc(x.publisher)}</td>`;
        if (c.key === 'enabled') return `<td class="center"><span class="badge ${x.enabled ? 'b-green' : 'b-muted'}">${x.enabled ? '已启用' : '已禁用'}</span></td>`;
        if (c.key === 'impactRank') return `<td class="center"><span class="badge ${imp}">${esc(x.impact)}</span></td>`;
        return `<td style="color:var(--text-secondary);">${esc(x.tip)}</td>`;
      }).join('');
      return `<tr class="${x.id === state.selectedStartupId ? 'is-selected' : ''}" data-stid="${esc(x.id)}">` +
        `<td><div class="cell-name-inner">${renderStartupIcon(x)}<strong class="proc-title">${esc(x.name)}</strong></div></td>${cells}</tr>`;
    }).join('');
    tbody.querySelectorAll('tr[data-stid]').forEach(tr => {
      tr.onclick = () => { state.selectedStartupId = tr.dataset.stid; renderStartup(); };
      tr.oncontextmenu = (ev) => {
        ev.preventDefault(); ev.stopPropagation(); closeAllMenus();
        state.selectedStartupId = tr.dataset.stid;
        renderStartup();
        const x = state.startupItems.find(it => it.id === tr.dataset.stid);
        if (!x) return;
        const menu = $('ctxMenu');
        menu.innerHTML =
          `<button class="ctx-item" type="button" data-sact="toggle">${x.enabled ? '禁用' : '启用'}</button>` +
          `<button class="ctx-item" type="button" ${!x.filePath ? 'disabled' : ''} data-sact="locate">打开文件所在位置</button>` +
          `<button class="ctx-item" type="button" ${!x.filePath ? 'disabled' : ''} data-sact="props">属性</button>` +
          `<button class="ctx-item" type="button" data-sact="search">在线搜索</button>`;
        menu.style.left = Math.min(window.innerWidth - 200, ev.clientX) + 'px';
        menu.style.top = Math.min(window.innerHeight - 180, Math.max(10, ev.clientY)) + 'px';
        menu.classList.add('open');
        menu.querySelectorAll('[data-sact]').forEach(b => b.onclick = () => {
          closeAllMenus();
          if (b.dataset.sact === 'toggle') post({ action: 'setStartup', id: x.id, enable: !x.enabled });
          if (b.dataset.sact === 'locate') post({ action: 'openLocation', path: x.filePath });
          if (b.dataset.sact === 'props') post({ action: 'openProperties', path: x.filePath });
          if (b.dataset.sact === 'search') post({ action: 'searchOnline', query: x.name });
        });
      };
    });
    if (stScroll) {
      stScroll.scrollTop = prevScrollTop;
      stScroll.scrollLeft = prevScrollLeft;
    }

    const sel = state.startupItems.find(x => x.id === state.selectedStartupId);
    $('btnStartupToggle').disabled = !sel;
    if (sel) {
      $('btnStartupToggle').textContent = sel.enabled ? '禁用' : '启用';
      $('startupSelected').textContent = `已选：${sel.name}`;
    } else {
      $('startupSelected').textContent = '未选中启动项';
    }
    $('startupCount').textContent = `已启用 ${state.startupItems.filter(x => x.enabled).length} / ${state.startupItems.length} 项`;
  }

  function renderRules(force = false) {
    if (!force && document.activeElement && document.activeElement.closest && document.activeElement.closest('#rulesList select')) {
      return;
    }
    const procs = state.snap ? state.snap.processes : [];
    const ruleMap = new Map(state.rules.map(r => [r.exeName.toLowerCase(), r]));
    const show = new Map();
    state.rules.forEach(r => show.set(r.exeName.toLowerCase(), { exeName: r.exeName, rule: r.rule, eco: r.ecoMode }));
    if (state.focusedRuleExe && !show.has(state.focusedRuleExe.toLowerCase())) {
      show.set(state.focusedRuleExe.toLowerCase(), { exeName: state.focusedRuleExe, rule: '自动', eco: false });
    }
    procs.filter(p => !p.protected && p.rule !== '自动').forEach(p => {
      if (!show.has(p.exeName.toLowerCase())) show.set(p.exeName.toLowerCase(), { exeName: p.exeName, rule: p.rule, eco: p.ecoMode });
    });

    const list = Array.from(show.values());
    if (state.focusedRuleExe) {
      const f = state.focusedRuleExe.toLowerCase();
      list.sort((a, b) => (a.exeName.toLowerCase() === f ? -1 : (b.exeName.toLowerCase() === f ? 1 : 0)));
    }

    const box = $('rulesList');
    const nextRulesSig = `${state.focusedRuleExe || ''}|` + list.map(r => `${r.exeName}:${ruleMap.get(r.exeName.toLowerCase())?.rule || r.rule}:${r.eco ? 1 : 0}`).join(';');
    if (state._rulesSig === nextRulesSig && box.children.length > 0) return;
    state._rulesSig = nextRulesSig;
    if (!list.length) {
      box.innerHTML = '<div class="muted">暂无已配置规则，请在「进程」页右键任意程序选择调度规则。</div>';
      return;
    }
    box.innerHTML = list.map(r => {
      const isF = state.focusedRuleExe && r.exeName.toLowerCase() === state.focusedRuleExe.toLowerCase();
      return `<div class="lock-row${isF ? ' is-focus-rule' : ''}" data-rule-exe="${esc(r.exeName)}">` +
        `<div><strong>${esc(r.exeName)}</strong>${isF ? ' <span class="badge b-blue">已定位</span>' : ''}${r.eco ? ' <span class="badge b-green">🍃 效率限速</span>' : ''}</div>` +
        `<div style="display:flex;gap:6px;align-items:center;">` +
          `<select class="rule-select" data-rex="${esc(r.exeName)}">` +
            ['自动', '优先 CCD0', '优先 CCD1', '优先小核限速', '高优先级'].map(opt => `<option value="${opt}"${ruleTopologyAvailable(opt) ? '' : ' disabled'}${(ruleMap.get(r.exeName.toLowerCase())?.rule || r.rule) === opt ? ' selected' : ''}>${opt}</option>`).join('') +
          `</select>` +
          `<button type="button" data-back="1">回进程页</button>` +
        `</div></div>`;
    }).join('');
    box.querySelectorAll('select[data-rex]').forEach(sel => sel.onchange = () => {
      const ruleVal = sel.value;
      const rex = sel.dataset.rex;
      sel.blur();
      post({ action: 'applyRule', exeName: rex, rule: ruleVal });
    });
    box.querySelectorAll('[data-back]').forEach(b => b.onclick = () => switchPage('processes'));
  }

  function renderFileLock(res) {
    const lockers = res.lockers || [];
    $('lockResultCard').innerHTML =
      `<div class="card-head"><span class="card-title">查询结果 · ${res.elapsedMs} ms</span><span class="badge ${lockers.length ? 'b-red' : 'b-green'}">${lockers.length} 个占用</span></div>` +
      `<div class="muted" style="word-break:break-all;">${esc(res.targetPath)}</div>` +
      (lockers.length ? lockers.map(l =>
        `<div class="lock-row"><div><strong>${esc(l.processName)}</strong> <span class="muted">PID ${l.pid}</span><div class="muted" style="font-size:11px;">${esc(l.appName)}</div></div>` +
        `<button class="btn-danger-ghost" type="button" data-kill-lock="${l.pid}">结束进程</button></div>`
      ).join('') : `<div class="muted">${esc(res.message)}</div>`);
    $('lockResultCard').querySelectorAll('[data-kill-lock]').forEach(b => b.onclick = () => post({ action: 'killTree', pid: Number(b.dataset.killLock) }));
  }

  function applySettings(s) {
    state.settings = s;
    applyResolvedTheme();
    $('pinToggle').classList.toggle('is-on', !!s.alwaysOnTop);
    $('pinnedBadge').style.display = s.alwaysOnTop ? 'inline-flex' : 'none';
    $('ifeoToggle').classList.toggle('is-on', !!s.replaceSystemTaskMgr);
    $('refreshRateSel').value = String(normalizeRefreshMs(s.refreshMs));
    if (Array.isArray(s.visibleProcCols) && s.visibleProcCols.length) state.procCols = s.visibleProcCols;
    if (Array.isArray(s.visibleDetailCols) && s.visibleDetailCols.length) state.detailCols = s.visibleDetailCols;
    if (Array.isArray(s.visibleStartupCols) && s.visibleStartupCols.length) state.startupCols = s.visibleStartupCols;
    if (s.procColWidths && typeof s.procColWidths === 'object') { state.procColWidths = s.procColWidths; state._procHeadSig = ''; }
    if (s.detailColWidths && typeof s.detailColWidths === 'object') { state.detailColWidths = s.detailColWidths; state._detailHeadSig = ''; }
    if (s.startupColWidths && typeof s.startupColWidths === 'object') { state.startupColWidths = s.startupColWidths; state._startupHeadSig = ''; }
    if (s.perfNavWidth) applyPerfNavWidth(s.perfNavWidth);
    state.groupByType = !!s.groupByType;
    const gbtn = $('btnGroupByType');
    if (gbtn) gbtn.classList.toggle('active', state.groupByType);
    if (s.procValueMode) state.valueMode = s.procValueMode;
    if (s.lastPerfTab) state.perfTab = s.lastPerfTab;
    if (s.cpuView === 'grid' || s.cpuView === 'overall') state.cpuView = s.cpuView;
    if (s.gpuView === 'engines' || s.gpuView === 'overall') state.gpuView = s.gpuView;
    state.showCoreLabels = !!s.showCoreLabels;
    state.showCorePercent = !!s.showCorePercent;
    state.sidebarCollapsed = !!s.sidebarCollapsed;
    $('tmSidebar').classList.toggle('is-collapsed', state.sidebarCollapsed);
    if (s.procFilter && ['all', 'gpu', 'suspect'].includes(s.procFilter)) {
      state.filter = s.procFilter;
      document.querySelectorAll('.filter-pill[data-f]').forEach(x => x.classList.toggle('active', x.dataset.f === state.filter));
    }
    if (s.procSortKey) state.sortKey = s.procSortKey;
    if (s.procSortDir === 'asc' || s.procSortDir === 'desc') state.sortDir = s.procSortDir;
    if (s.detailSortKey) state.detailSortKey = s.detailSortKey;
    if (s.detailSortDir === 'asc' || s.detailSortDir === 'desc') state.detailSortDir = s.detailSortDir;
    if (s.startupSortKey) state.startupSortKey = s.startupSortKey;
    if (s.startupSortDir === 'asc' || s.startupSortDir === 'desc') state.startupSortDir = s.startupSortDir;
    if (!state._settingsInitialized && s.lastPage && ['processes', 'performance', 'startup', 'details', 'rules', 'locks', 'settings'].includes(s.lastPage)) {
      switchPage(s.lastPage, false);
    }
    state._settingsInitialized = true;
  }

  // 事件绑定（标题栏拖拽阈值 + 双击放大/还原，绝不吞双击事件）
  let dragPending = { active: false, x: 0, y: 0 };
  const titlebarEl = $('tmTitlebar');
  titlebarEl.addEventListener('mousedown', (e) => {
    if (e.button !== 0 || e.target.closest('button, input, select, a')) return;
    dragPending = { active: true, x: e.clientX, y: e.clientY };
  });
  window.addEventListener('mousemove', (e) => {
    if (!dragPending.active) return;
    if ((e.buttons & 1) === 0) { dragPending.active = false; return; }
    if (Math.hypot(e.clientX - dragPending.x, e.clientY - dragPending.y) > 4) {
      dragPending.active = false;
      post({ action: 'dragStart' });
    }
  });
  window.addEventListener('mouseup', () => { dragPending.active = false; });
  titlebarEl.addEventListener('dblclick', (e) => {
    if (e.target.closest('button, input, select, a')) return;
    dragPending.active = false;
    post({ action: 'winMax' });
  });
  $('btnWinMin').onclick = () => post({ action: 'winMin' });
  $('btnWinMax').onclick = () => post({ action: 'winMax' });
  $('btnWinClose').onclick = () => post({ action: 'winClose' });
  document.querySelectorAll('.tm-resize-edge').forEach(el => {
    el.addEventListener('mousedown', (e) => {
      if (e.button !== 0) return;
      e.preventDefault();
      e.stopPropagation();
      post({ action: 'resizeStart', edge: el.dataset.resize });
    });
  });
  let resizeRaf = 0;
  window.addEventListener('resize', () => {
    if (resizeRaf) cancelAnimationFrame(resizeRaf);
    resizeRaf = requestAnimationFrame(() => {
      resizeRaf = 0;
      if (state.page === 'performance' && state.snap) renderPerformance();
    });
  });
  $('btnToggleNav').onclick = () => {
    state.sidebarCollapsed = $('tmSidebar').classList.toggle('is-collapsed');
    saveUiPrefs();
  };
  document.querySelectorAll('.nav-item[data-page]').forEach(b => b.onclick = () => switchPage(b.dataset.page));
  document.querySelectorAll('.filter-pill[data-f]').forEach(b => b.onclick = () => {
    state.filter = b.dataset.f;
    document.querySelectorAll('.filter-pill[data-f]').forEach(x => x.classList.toggle('active', x === b));
    saveUiPrefs();
    renderProcesses();
  });
  $('globalSearch').oninput = () => { if (state.page === 'details') renderDetails(); else if (state.page === 'startup') renderStartup(); else renderProcesses(); };

  $('btnRunNew').onclick = $('btnRunNewPerf').onclick = $('btnRunNewDetail').onclick = () => openScopedModal('runModal');
  $('btnCloseRun').onclick = () => closeScopedModal('runModal');
  $('btnExecRun').onclick = () => {
    const cmd = $('runInput').value.trim();
    const asAdmin = !!($('runAsAdmin') && $('runAsAdmin').checked);
    closeScopedModal('runModal');
    if (cmd) post({ action: 'runCommand', cmd, asAdmin });
  };
  $('btnBrowseRunExe').onclick = () => post({ action: 'browseRunExe' });
  $('btnRestartExplorer').onclick = () => { closeScopedModal('runModal'); post({ action: 'runCommand', cmd: '__restart_explorer__' }); };
  $('btnOpenCmd').onclick = () => { closeScopedModal('runModal'); post({ action: 'runCommand', cmd: 'cmd.exe', asAdmin: !!($('runAsAdmin') && $('runAsAdmin').checked) }); };
  $('btnOpenServices').onclick = () => { closeScopedModal('runModal'); post({ action: 'runCommand', cmd: '__open_services__' }); };
  $('btnOpenResmonModal').onclick = $('btnOpenResmon').onclick = () => { closeScopedModal('runModal'); post({ action: 'runCommand', cmd: '__open_resmon__' }); };
  $('btnOpenMsSettings').onclick = () => { closeScopedModal('runModal'); post({ action: 'runCommand', cmd: 'ms-settings:' }); };
  $('btnOpenSysTaskmgr').onclick = () => { closeScopedModal('runModal'); post({ action: 'runCommand', cmd: 'taskmgr.exe' }); };

  $('btnGroupByType').onclick = () => {
    state.groupByType = !state.groupByType;
    $('btnGroupByType').classList.toggle('active', state.groupByType);
    saveUiPrefs();
    renderProcesses();
  };
  $('btnSummaryView').onclick = () => toggleSummaryMode(true);
  $('btnExitSummary').onclick = () => toggleSummaryMode(false);
  $('perfNavList').addEventListener('dblclick', (e) => {
    if (!e.target.closest('button')) toggleSummaryMode();
  });

  // Priority & Affinity modal events
  document.querySelectorAll('#affPrioRow [data-prio]').forEach(b => {
    b.onclick = () => {
      state.affSelectedPrio = b.dataset.prio;
      document.querySelectorAll('#affPrioRow [data-prio]').forEach(x => x.classList.toggle('active', x === b));
    };
  });
  $('btnCloseAff').onclick = $('btnCancelAff').onclick = () => closeScopedModal('affinityModal');
  $('btnApplyAff').onclick = () => {
    if (state.affTargetPid == null) return;
    let mask = 0n;
    document.querySelectorAll('#affCoreGrid input[type="checkbox"]').forEach(chk => {
      if (chk.checked) mask |= (1n << BigInt(Number(chk.dataset.coreIdx)));
    });
    post({ action: 'setProcPriority', pid: state.affTargetPid, level: state.affSelectedPrio });
    if (mask > 0n) post({ action: 'setProcAffinity', pid: state.affTargetPid, mask: mask.toString() });
    closeScopedModal('affinityModal');
  };

  $('btnTrimAll').onclick = () => post({ action: 'trimAll' });
  $('cmdKill').onclick = $('btnKillDetail').onclick = () => { const p = getSelectedProc(); if (p) post({ action: 'killTree', pid: p.pid }); };
  $('cmdEco').onclick = () => { const p = getSelectedProc(); if (p) post({ action: 'setEco', pid: p.pid, eco: !p.ecoMode }); };
  $('cmdFreeze').onclick = () => { const p = getSelectedProc(); if (p && !p.protected && !p.antiCheat) post({ action: 'setFreeze', pid: p.pid, processIdentity: p.processIdentity, freeze: !p.frozen }); };
  $('cmdRuleJump').onclick = () => { const p = getSelectedProc(); if (p && !p.protected) jumpToRule(p.pid, p.exeName); };

  const togglePause = () => {
    state.paused = !state.paused;
    state.pauseGen = (state.pauseGen || 0) + 1;
    if (!state.paused) {
      badPacketActive = false;
      received = performance.now();
      staleNotice(false);
    }
    ['btnPauseRefresh', 'btnPausePerf'].forEach(id => {
      const btn = $(id);
      if (!btn) return;
      btn.classList.toggle('is-active', state.paused);
      btn.innerHTML = `${state.paused ? icoPlaySvg : icoPauseSvg}${trTm(state.paused ? '继续刷新' : '暂停刷新')}`;
    });
    post({ action: 'setPaused', paused: state.paused, clientGen: state.pauseGen });
    toast(trTm(state.paused ? '已暂停刷新' : '已恢复刷新'));
  };
  $('btnPauseRefresh').onclick = $('btnPausePerf').onclick = togglePause;

  $('btnOpenCols').onclick = openSelectColsModal;
  $('btnCancelCols').onclick = () => closeScopedModal('selectColsModal');
  $('btnResetCols').onclick = () => {
    const defs = new Set(detailColDefs.filter(c => c.def).map(c => c.key));
    document.querySelectorAll('#selectColsList input[type="checkbox"]').forEach(chk => chk.checked = defs.has(chk.dataset.colKey));
  };
  $('btnApplyCols').onclick = () => {
    const next = [];
    document.querySelectorAll('#selectColsList input[type="checkbox"]').forEach(chk => { if (chk.checked) next.push(chk.dataset.colKey); });
    state.detailCols = next;
    saveUiPrefs();
    closeScopedModal('selectColsModal');
    renderDetails();
  };

  $('btnStartupToggle').onclick = () => {
    const sel = state.startupItems.find(x => x.id === state.selectedStartupId);
    if (sel) post({ action: 'setStartup', id: sel.id, enable: !sel.enabled });
  };
  $('btnStartupLocate').onclick = () => {
    const sel = state.startupItems.find(x => x.id === state.selectedStartupId);
    if (sel) post({ action: 'openLocation', path: sel.filePath });
  };
  $('btnStartupRefresh').onclick = () => post({ action: 'getStartup' });

  // Performance splitter drag-resize (pointer capture + rAF redraw + E02 capture-loss/blur recovery)
  const perfSplitter = $('perfSplitter');
  if (perfSplitter) {
    let spPid = -1;
    let spStartX = 0;
    let spStartW = 240;
    let spRaf = 0;
    const endSp = (commit) => {
      if (spPid === -1 && !state.colInteracting && !perfSplitter.classList.contains('is-dragging')) return;
      const prevPid = spPid;
      spPid = -1;
      if (spRaf) { cancelAnimationFrame(spRaf); spRaf = 0; }
      if (prevPid !== -1) {
        try { perfSplitter.releasePointerCapture(prevPid); } catch (_) {}
      }
      state.colInteracting = false;
      perfSplitter.classList.remove('is-dragging');
      document.body.style.cursor = '';
      if (commit) saveUiPrefs();
      if (state.pendingSnapRender && state.snap && !state.paused) {
        state.pendingSnapRender = false;
        if (state.page === 'performance') renderPerformance();
        else if (state.page === 'processes') renderProcesses();
        else if (state.page === 'details') renderDetails();
        else if (state.page === 'rules') renderRules();
      }
    };
    perfSplitter.addEventListener('pointerdown', (e) => {
      if (e.button !== 0) return;
      e.preventDefault();
      e.stopPropagation();
      const navEl = $('perfNavList');
      spStartX = e.clientX;
      spStartW = navEl ? Math.round(navEl.getBoundingClientRect().width) : (state.perfNavWidth || 240);
      spPid = e.pointerId;
      state.colInteracting = true;
      perfSplitter.classList.add('is-dragging');
      document.body.style.cursor = 'col-resize';
      try { perfSplitter.setPointerCapture(e.pointerId); } catch (_) {}
    });
    perfSplitter.addEventListener('pointermove', (e) => {
      if (spPid === -1) return;
      applyPerfNavWidth(spStartW + (e.clientX - spStartX));
      if (!spRaf && state.page === 'performance' && state.snap) {
        spRaf = requestAnimationFrame(() => { spRaf = 0; renderPerformance(); });
      }
    });
    perfSplitter.addEventListener('pointerup', () => { if (spPid !== -1) endSp(true); });
    perfSplitter.addEventListener('pointercancel', () => endSp(false));
    perfSplitter.addEventListener('lostpointercapture', () => endSp(false));
    window.addEventListener('blur', () => endSp(false));
    document.addEventListener('visibilitychange', () => { if (document.hidden) endSp(false); });
  }

  // Performance detail right-click & double-click graph toggle
  const perfDetailEl = $('perfDetailPane');
  if (perfDetailEl) {
    perfDetailEl.addEventListener('dblclick', (e) => {
      if (state.perfTab === 'cpu' && (e.target.closest('.cpu-grid') || e.target.closest('.big-canvas-box'))) {
        state.cpuView = state.cpuView === 'grid' ? 'overall' : 'grid';
        saveUiPrefs();
        renderPerformance();
      } else if (state.perfTab.startsWith('gpu-') && (e.target.closest('.gpu-eng-grid') || e.target.closest('.big-canvas-box'))) {
        state.gpuView = state.gpuView === 'engines' ? 'overall' : 'engines';
        saveUiPrefs();
        renderPerformance();
      }
    });
    perfDetailEl.addEventListener('contextmenu', (ev) => {
      if (!state.snap) return;
      ev.preventDefault(); ev.stopPropagation(); closeAllMenus();
      const menu = $('perfCtxMenu');
      const cpuItems = state.perfTab === 'cpu'
        ? `<button class="ctx-item" type="button" data-pcact="grid"><span><span class="ctx-check">${state.cpuView === 'grid' ? '✓' : ''}</span>逻辑处理器</span></button>` +
          `<button class="ctx-item" type="button" data-pcact="overall"><span><span class="ctx-check">${state.cpuView === 'overall' ? '✓' : ''}</span>总利用率</span></button>` +
          '<div class="ctx-sep"></div>' +
          `<button class="ctx-item" type="button" data-pcact="toggleCoreLabels"><span><span class="ctx-check">${state.showCoreLabels ? '✓' : ''}</span>显示核心编号</span></button>` +
          `<button class="ctx-item" type="button" data-pcact="toggleCorePercent"><span><span class="ctx-check">${state.showCorePercent ? '✓' : ''}</span>显示核心占比</span></button>` +
          '<div class="ctx-sep"></div>'
        : '';
      const gpuItems = state.perfTab.startsWith('gpu-')
        ? `<button class="ctx-item" type="button" data-pcact="gpuEngines"><span><span class="ctx-check">${state.gpuView === 'engines' ? '✓' : ''}</span>四引擎分图</span></button>` +
          `<button class="ctx-item" type="button" data-pcact="gpuOverall"><span><span class="ctx-check">${state.gpuView === 'overall' ? '✓' : ''}</span>总利用率</span></button>` +
          '<div class="ctx-sep"></div>'
        : '';
      menu.innerHTML = cpuItems + gpuItems + `<button class="ctx-item" type="button" data-pcact="copy"><span>复制硬件信息</span></button>`;
      menu.style.left = Math.min(window.innerWidth - 190, ev.clientX) + 'px';
      menu.style.top = Math.min(window.innerHeight - 220, Math.max(10, ev.clientY)) + 'px';
      menu.classList.add('open');
      menu.querySelectorAll('[data-pcact]').forEach(b => b.onclick = () => {
        closeAllMenus();
        const act = b.dataset.pcact;
        if (act === 'grid' || act === 'overall') { state.cpuView = act; saveUiPrefs(); renderPerformance(); }
        if (act === 'toggleCoreLabels') { state.showCoreLabels = !state.showCoreLabels; saveUiPrefs(); renderPerformance(); }
        if (act === 'toggleCorePercent') { state.showCorePercent = !state.showCorePercent; saveUiPrefs(); renderPerformance(); }
        if (act === 'gpuEngines') { state.gpuView = 'engines'; saveUiPrefs(); renderPerformance(); }
        if (act === 'gpuOverall') { state.gpuView = 'overall'; saveUiPrefs(); renderPerformance(); }
        if (act === 'copy') {
          const hw = state.snap.hardware;
          const txt = [
            `CPU: ${hw.cpuTopology.modelName} (${hw.cpuTopology.physicalCores}核 ${hw.cpuTopology.logicalProcessors}线程)`,
            `内存: ${hw.memoryUsedGb.toFixed(1)} / ${hw.memoryTotalGb.toFixed(1)} GB`,
            ...(hw.gpus || []).map((g, i) => `GPU ${i}: ${g.name} (${g.kind})`)
          ].join('\n');
          copyText(txt, '已复制硬件信息');
        }
      });
    });
  }

  // Enter runs command in modal
  $('runInput').addEventListener('keydown', (e) => {
    if (e.key === 'Enter') { e.preventDefault(); $('btnExecRun').click(); }
  });

  // Win11 native keyboard shortcuts + Hold Ctrl to temporarily freeze live refresh
  window.addEventListener('keydown', (e) => {
    if (handleScopedModalKey(e)) return;
    if (e.key === 'Control' && !state.ctrlHeld) {
      state.ctrlHeld = true;
      return;
    }
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'f') {
      e.preventDefault();
      $('globalSearch').focus();
      $('globalSearch').select();
      return;
    }
    if (e.key === 'Escape') {
      closeAllMenus();
      if (document.activeElement === $('globalSearch') && $('globalSearch').value) {
        $('globalSearch').value = '';
        if (state.page === 'details') renderDetails();
        else if (state.page === 'startup') renderStartup();
        else renderProcesses();
      }
      return;
    }
    if (e.key === 'F5') {
      e.preventDefault();
      post({ action: 'forceRefresh' });
      toast('已刷新');
      return;
    }
    const inInput = !!e.target.closest('input, textarea, select');
    if (inInput) return;

    if (e.key === 'Delete' && (state.page === 'processes' || state.page === 'details')) {
      const p = getSelectedProc();
      if (p && !p.protected) { e.preventDefault(); post({ action: 'killTree', pid: p.pid }); }
      return;
    }
    if ((e.key === 'ArrowDown' || e.key === 'ArrowUp') && ['processes', 'details', 'startup'].includes(state.page)) {
      e.preventDefault();
      const tbodyId = state.page === 'startup' ? 'startupTbody' : (state.page === 'details' ? 'detailTbody' : 'procTbody');
      const attr = state.page === 'startup' ? 'data-stid' : 'data-pid';
      const rows = Array.from($(tbodyId).querySelectorAll(`tr[${attr}]`));
      if (!rows.length) return;
      const curId = String(state.page === 'startup' ? state.selectedStartupId : state.selectedPid);
      let idx = rows.findIndex(r => r.getAttribute(attr) === curId);
      idx = e.key === 'ArrowDown' ? Math.min(rows.length - 1, idx + 1) : Math.max(0, idx <= 0 ? 0 : idx - 1);
      const nextEl = rows[idx];
      if (state.page === 'startup') { state.selectedStartupId = nextEl.getAttribute(attr); renderStartup(); }
      else {
        state.selectedPid = Number(nextEl.getAttribute(attr));
        if (state.page === 'details') renderDetails(); else renderProcesses();
      }
      const after = $(tbodyId).querySelector(`tr[${attr}="${CSS.escape(nextEl.getAttribute(attr))}"]`);
      if (after) after.scrollIntoView({ block: 'nearest' });
      return;
    }
    if ((e.key === 'ArrowRight' || e.key === 'ArrowLeft') && state.page === 'processes' && state.selectedPid != null) {
      const tr = $('procTbody').querySelector(`tr[data-pid="${state.selectedPid}"]`);
      const expBtn = tr ? tr.querySelector('[data-exp-key]') : null;
      if (expBtn) {
        e.preventDefault();
        state.expanded[expBtn.dataset.expKey] = (e.key === 'ArrowRight');
        renderProcesses();
      }
    }
  });
  window.addEventListener('keyup', (e) => {
    if (e.key === 'Control' && state.ctrlHeld) {
      state.ctrlHeld = false;
      if (state.snap) {
        if (state.page === 'processes') renderProcesses();
        else if (state.page === 'details') renderDetails();
      }
    }
  });
  window.addEventListener('blur', () => {
    if (state.ctrlHeld) state.ctrlHeld = false;
  });

  $('btnPickLockFile').onclick = () => post({ action: 'pickFileForLock' });
  $('pinToggle').onclick = () => {
    const next = !state.settings.alwaysOnTop;
    state.settings.alwaysOnTop = next;
    $('pinToggle').classList.toggle('is-on', next);
    $('pinnedBadge').style.display = next ? 'inline-flex' : 'none';
    post({ action: 'setPinned', pinned: next });
  };
  $('themeSelect').onchange = () => {
    const t = $('themeSelect').value;
    state.settings.theme = t;
    state.settings.followMaxToolTheme = (t === 'follow');
    applyResolvedTheme();
    post({ action: 'setTheme', theme: t });
  };
  $('ifeoToggle').onclick = () => post({ action: 'setReplaceTaskMgr', enable: !state.settings.replaceSystemTaskMgr });
  $('refreshRateSel').onchange = () => post({ action: 'setRefreshMs', ms: Number($('refreshRateSel').value) });

  // 接收 C# 后端消息
  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener('message', (ev) => {
      const msg = ev.data;
      if (!msg || !msg.type) return;
      if (msg.type === 'toast') toast(msg.payload);
      else if (msg.type === 'hostAppearance') {
        state.hostAppearance = Object.assign({}, state.hostAppearance, msg.payload || {});
        applyResolvedTheme();
      }
      else if (msg.type === 'windowState') {
        const maximized = !!(msg.payload && msg.payload.maximized);
        document.body.classList.toggle('is-maximized', maximized);
        const btn = $('btnWinMax');
        if (btn) {
          btn.innerHTML = maximized ? icoRestoreSvg : icoMaxSvg;
          btn.title = maximized ? '还原' : '最大化';
        }
      }
      else if (msg.type === 'procPriorityAffinity') applyAffinityPayload(msg.payload);
      else if (msg.type === 'runExePicked' && msg.payload) { $('runInput').value = msg.payload; }
      else if (msg.type === 'summaryMode') {
        state.summaryMode = !!(msg.payload && msg.payload.enabled);
        document.body.classList.toggle('is-summary-view', state.summaryMode);
      }
      else if (msg.type === 'settings') applySettings(msg.payload);
      else if (msg.type === 'startup') {
        if (typeof msg.gen === 'number') {
          if (state.lastStartupGen && msg.gen < state.lastStartupGen) return;
          state.lastStartupGen = msg.gen;
        }
        state.startupItems = msg.payload || [];
        if (state.page === 'startup') renderStartup();
      }
      else if (msg.type === 'rules') { state.rules = msg.payload || []; if (state.page === 'rules') renderRules(true); }
      else if (msg.type === 'fileLock') renderFileLock(msg.payload);
      else if (msg.type === 'sampleError') { if (!state.paused) { badPacketActive = false; received = -Infinity; staleNotice(true); } }
      else if (msg.type === 'snapshot') {
        const isForced = !!msg.forced;
        // E01: 暂停状态下丢弃普通在途快照；取消暂停后也丢弃早于当前代次的旧在途包（手动强制刷新 forced=true 放行）
        if (state.paused && !isForced) return;
        if (!isForced && typeof msg.clientGen === 'number' && msg.clientGen < (state.pauseGen || 0)) return;
        if (!isForced && typeof msg.gen === 'number' && state.lastHostGen >= 0 && msg.gen < state.lastHostGen) return;
        if (typeof msg.gen === 'number' && msg.gen > state.lastHostGen) state.lastHostGen = msg.gen;
        if (!isValidSnapshotPayload(msg.payload)) {
          badPacketActive = true;
          if (!state.paused) staleNotice(true, trTm('收到异常快照 · 已保留上次有效读数'));
          return;
        }
        badPacketActive = false;
        received = performance.now(); staleNotice(false);
        state.snap = msg.payload;
        state.tickSeq++;
        const activeGpuKeys = new Set();
        (state.snap.hardware.gpus || []).forEach((g, gi) => {
          const gKey = g.luid || g.pciLocation || `${g.name || 'gpu'}#${gi}`;
          activeGpuKeys.add(gKey);
          if (!state.gpuEngineHistory[gKey]) {
            const mk = (val) => { const a = Array(PERF_WINDOW_POINTS).fill(0); a[PERF_WINDOW_POINTS - 1] = val; return a; };
            state.gpuEngineHistory[gKey] = {
              e3d: mk(g.engine3dPercent || 0),
              ecopy: mk(g.engineCopyPercent || 0),
              edec: mk(g.engineVideoDecodePercent || 0),
              eenc: mk(g.engineVideoEncodePercent || 0)
            };
          } else {
            const h = state.gpuEngineHistory[gKey];
            h.e3d.shift(); h.e3d.push(g.engine3dPercent || 0);
            h.ecopy.shift(); h.ecopy.push(g.engineCopyPercent || 0);
            h.edec.shift(); h.edec.push(g.engineVideoDecodePercent || 0);
            h.eenc.shift(); h.eenc.push(g.engineVideoEncodePercent || 0);
          }
        });
        for (const k of Object.keys(state.gpuEngineHistory)) {
          if (!activeGpuKeys.has(k)) delete state.gpuEngineHistory[k];
        }
        const activeDiskKeys = new Set();
        (state.snap.hardware.disks || []).forEach((d, di) => {
          const dKey = d.instanceName || d.label || String(di);
          activeDiskKeys.add(dKey);
          if (!state.diskRateHistory[dKey]) {
            const mk = (val) => { const a = Array(PERF_WINDOW_POINTS).fill(0); a[PERF_WINDOW_POINTS - 1] = val; return a; };
            state.diskRateHistory[dKey] = {
              read: mk(d.readMbPerSec || 0),
              write: mk(d.writeMbPerSec || 0)
            };
          } else {
            const dh = state.diskRateHistory[dKey];
            dh.read.shift(); dh.read.push(d.readMbPerSec || 0);
            dh.write.shift(); dh.write.push(d.writeMbPerSec || 0);
          }
        });
        for (const k of Object.keys(state.diskRateHistory)) {
          if (!activeDiskKeys.has(k)) delete state.diskRateHistory[k];
        }
        const cores = state.snap.hardware.corePercents || [];
        if (state.coreHistory.length !== cores.length) {
          state.coreHistory = cores.map(v => { const a = Array(PERF_WINDOW_POINTS).fill(0); a[PERF_WINDOW_POINTS - 1] = v; return a; });
        } else {
          cores.forEach((v, i) => { state.coreHistory[i].shift(); state.coreHistory[i].push(v); });
        }
        if (!state.colInteracting && !state.ctrlHeld && !state.pointerDown && Date.now() >= state.deferUntil) {
          if (state.page === 'processes') renderProcesses();
          else if (state.page === 'performance') renderPerformance();
          else if (state.page === 'details') renderDetails();
          else if (state.page === 'rules') renderRules();
          if (tmLang === 'en-US') applyTaskMgrDomLocale(document.body);
        } else {
          state.pendingSnapRender = true;
        }
      }
    });
  }

  // 全局鼠标按下期间延后快照 DOM 重绘，彻底杜绝任何页面的“要点两下才切过去”吞点击问题
  let deferFlushTimer = 0;
  const scheduleDeferredFlush = (delayMs = 95) => {
    if (deferFlushTimer) clearTimeout(deferFlushTimer);
    deferFlushTimer = setTimeout(() => {
      deferFlushTimer = 0;
      if (!state.pendingSnapRender || state.pointerDown || state.colInteracting || state.ctrlHeld || !state.snap) return;
      state.pendingSnapRender = false;
      if (state.page === 'processes') renderProcesses();
      else if (state.page === 'performance') renderPerformance();
      else if (state.page === 'details') renderDetails();
      else if (state.page === 'rules') renderRules();
    }, delayMs);
  };
  window.addEventListener('pointerdown', () => { state.pointerDown = true; }, true);
  const releasePointer = () => {
    if (!state.pointerDown) return;
    state.pointerDown = false;
    state.deferUntil = Date.now() + 90;
    scheduleDeferredFlush(95);
  };
  window.addEventListener('pointerup', releasePointer, true);
  window.addEventListener('pointercancel', releasePointer, true);
  window.addEventListener('blur', releasePointer);

  document.addEventListener('input', (ev) => {
    const el = ev.target;
    if (el && el.tagName === 'INPUT' && el.type === 'range') {
      const min = parseFloat(el.min || '0'), max = parseFloat(el.max || '100'), val = parseFloat(el.value || '0');
      el.style.setProperty('--mt-pct', (max > min ? Math.max(0, Math.min(100, ((val - min) / (max - min)) * 100)) : 0).toFixed(1) + '%');
    }
  }, true);
  post({ action: 'ready' });
})();
