/* MaxTool 双语运行时：界面文案与属性的即时翻译（zh-CN / en-US / auto） */
(function () {
  "use strict";

  const CJK_RE = /[\u4e00-\u9fff]/;
  const SKIPPED_TAGS = new Set(["SCRIPT", "STYLE", "NOSCRIPT"]);
  const TRANSLATED_ATTRS = ["title", "placeholder", "aria-label"];
  const CORE_CHROME = "#topBar, #mtSideRail, #qamRail, #egpuSheet";
  const CHROME_ELEMENT_IDS = ["mtSideRail", "topBar", "qamRail", "egpuSheet"];
  const FALLBACK_TITLE = "MaxTool · 掌机全能控制中心";

  let requestedPref = "auto";
  let systemLanguage = (typeof navigator !== "undefined" && navigator.language) ? navigator.language : "zh-CN";
  let activeLanguage = "zh-CN";
  let storedTitle = null;
  let mutationObserver = null;
  let queuedNodes = new Set();
  let flushQueued = false;
  let mutating = false;

  const hasOwn = (obj, key) => !!obj && Object.prototype.hasOwnProperty.call(obj, key);

  function normalizePref(raw) {
    if (typeof raw !== "string" || !raw.trim()) return "auto";
    const token = raw.trim().toLowerCase();
    if (token === "en" || token === "english" || token.startsWith("en-") || token.startsWith("en_")) return "en-US";
    if (token === "zh" || token === "chinese" || token.startsWith("zh-") || token.startsWith("zh_")) return "zh-CN";
    return "auto";
  }

  function getEffectiveLang(pref, sysLang) {
    const normalized = normalizePref(pref !== undefined ? pref : requestedPref);
    if (normalized !== "auto") return normalized;
    const candidate = (sysLang !== undefined && sysLang !== null && sysLang !== "") ? sysLang : systemLanguage;
    return String(candidate).trim().toLowerCase().startsWith("zh") ? "zh-CN" : "en-US";
  }

  function bundleFor(lang) {
    const locales = window.MaxTool_I18N_LOCALES || {};
    return locales[lang] || null;
  }

  function tr(text, forceLang) {
    if (text === null || text === undefined) return "";
    const source = String(text);
    const lang = forceLang || activeLanguage;
    if (lang === "zh-CN" || source === "" || !CJK_RE.test(source)) return source;

    const bundle = bundleFor(lang);
    if (!bundle) return source;

    const leadWs = (/^\s*/.exec(source) || [""])[0];
    const trailWs = (/\s*$/.exec(source) || [""])[0];
    const core = source.slice(leadWs.length, source.length - trailWs.length);
    if (!core) return source;

    if (hasOwn(bundle.exact, core)) return leadWs + bundle.exact[core] + trailWs;

    let translated = core;
    if (Array.isArray(bundle.patterns)) {
      for (const rule of bundle.patterns) {
        const matcher = rule[0];
        if (!matcher.test(translated)) continue;
        matcher.lastIndex = 0;
        translated = translated.replace(matcher, rule[1]);
        if (!CJK_RE.test(translated)) break;
      }
    }
    // 正则规则可能把整句压成了一个固定词条，再查一次精确表。
    if (CJK_RE.test(translated) && hasOwn(bundle.exact, translated)) {
      translated = bundle.exact[translated];
    }
    return leadWs + translated + trailWs;
  }

  function shouldSkipElement(el) {
    if (!el || el.nodeType !== 1) return false;
    if (SKIPPED_TAGS.has(el.tagName)) return true;
    return !!(el.dataset && el.dataset.noI18n === "true");
  }

  function isInsideSkippedAncestor(node, stopRoot) {
    let current = node.nodeType === 1 ? node : node.parentElement;
    while (current && current !== stopRoot) {
      if (shouldSkipElement(current)) return true;
      // 代码与日志默认保持原样，只有明确打开开关或整段正好是词条时才翻译。
      if ((current.tagName === "CODE" || current.tagName === "PRE") && current.dataset?.i18nAllow !== "true") {
        const rawText = (current.textContent || "").trim();
        const bundle = bundleFor(activeLanguage);
        if (!hasOwn(bundle?.exact, rawText)) return true;
      }
      current = current.parentElement;
    }
    return false;
  }

  function translateTextNode(node, cacheOriginal) {
    const value = node.nodeValue;
    if (!value || !value.trim()) return;

    if (cacheOriginal) {
      if (node.__mtTextSource === undefined || value !== node.__mtTextApplied) {
        node.__mtTextSource = value;
      }
      const source = node.__mtTextSource;
      const next = activeLanguage === "en-US" ? tr(source, "en-US") : source;
      if (value !== next) {
        node.nodeValue = next;
      }
      node.__mtTextApplied = node.nodeValue;
    } else if (activeLanguage === "en-US" && CJK_RE.test(value)) {
      const next = tr(value, "en-US");
      if (next !== value) {
        node.nodeValue = next;
      }
    }
  }

  function translateElementAttrs(el, cacheOriginal) {
    if (!el || el.nodeType !== 1 || shouldSkipElement(el)) return;
    for (const attr of TRANSLATED_ATTRS) {
      if (!el.hasAttribute(attr)) continue;
      const value = el.getAttribute(attr);
      if (!value) continue;

      if (cacheOriginal) {
        if (!el.__mtAttrSource) el.__mtAttrSource = {};
        if (!el.__mtAttrApplied) el.__mtAttrApplied = {};
        if (el.__mtAttrSource[attr] === undefined || value !== el.__mtAttrApplied[attr]) {
          el.__mtAttrSource[attr] = value;
        }
        const source = el.__mtAttrSource[attr];
        const next = activeLanguage === "en-US" ? tr(source, "en-US") : source;
        if (value !== next) {
          el.setAttribute(attr, next);
        }
        el.__mtAttrApplied[attr] = el.getAttribute(attr);
      } else if (activeLanguage === "en-US" && CJK_RE.test(value)) {
        const next = tr(value, "en-US");
        if (next !== value) {
          el.setAttribute(attr, next);
        }
      }
    }
  }

  function localizeElement(rootEl, options) {
    if (!rootEl || (rootEl.nodeType === 1 && rootEl.closest("[data-no-i18n=true]"))) return;
    const cacheOriginal = !!(options && options.cacheOriginal);
    if (!cacheOriginal && activeLanguage === "zh-CN") return;

    if (rootEl.nodeType === 1) {
      if (shouldSkipElement(rootEl)) return;
      translateElementAttrs(rootEl, cacheOriginal);
    }

    const walker = document.createTreeWalker(rootEl, NodeFilter.SHOW_ELEMENT | NodeFilter.SHOW_TEXT, null);
    let node;
    while ((node = walker.nextNode())) {
      if (node.nodeType === 1) {
        if (shouldSkipElement(node) || isInsideSkippedAncestor(node, rootEl)) continue;
        translateElementAttrs(node, cacheOriginal);
        const english = node.dataset && node.dataset.i18nEn;
        if (!english) continue;
        if (cacheOriginal) {
          if (node.__mtOverrideSource === undefined) node.__mtOverrideSource = node.textContent;
          node.textContent = activeLanguage === "en-US" ? english : node.__mtOverrideSource;
        } else if (activeLanguage === "en-US") {
          node.textContent = english;
        }
      } else if (node.nodeType === 3) {
        if (node.parentElement && node.parentElement.dataset && node.parentElement.dataset.i18nEn) continue;
        if (isInsideSkippedAncestor(node, rootEl)) continue;
        translateTextNode(node, cacheOriginal);
      }
    }
  }

  function needsOriginalCache(element) {
    return !!(element && element.closest && element.closest(CORE_CHROME));
  }

  function flushPendingMutations() {
    flushQueued = false;
    if (activeLanguage !== "en-US" || queuedNodes.size === 0) {
      queuedNodes.clear();
      return;
    }
    const batch = Array.from(queuedNodes);
    queuedNodes.clear();
    mutating = true;
    try {
      for (const node of batch) {
        if (!node || !node.isConnected) continue;
        if (node.nodeType === 1) {
          localizeElement(node, { cacheOriginal: needsOriginalCache(node) });
        } else if (node.nodeType === 3) {
          if (node.parentElement && !isInsideSkippedAncestor(node, document.body)) {
            translateTextNode(node, needsOriginalCache(node.parentElement));
          }
        }
      }
    } finally {
      mutating = false;
    }
  }

  function scheduleFlush() {
    if (flushQueued) return;
    flushQueued = true;
    if (typeof requestAnimationFrame === "function") {
      requestAnimationFrame(flushPendingMutations);
    } else {
      setTimeout(flushPendingMutations, 0);
    }
  }

  function syncLiveObserver() {
    if (typeof MutationObserver === "undefined" || !document.body) return;
    if (activeLanguage !== "en-US") {
      if (mutationObserver) {
        mutationObserver.disconnect();
        mutationObserver = null;
        queuedNodes.clear();
      }
      return;
    }
    if (mutationObserver) return;

    mutationObserver = new MutationObserver((mutations) => {
      if (mutating || activeLanguage !== "en-US") return;
      for (const record of mutations) {
        if (record.type === "characterData" && record.target && CJK_RE.test(record.target.nodeValue || "")) {
          queuedNodes.add(record.target);
        } else if (record.type === "childList" && record.addedNodes) {
          for (const added of record.addedNodes) {
            if (added.nodeType === 1 || (added.nodeType === 3 && CJK_RE.test(added.nodeValue || ""))) {
              queuedNodes.add(added);
            }
          }
        }
      }
      if (queuedNodes.size > 0) scheduleFlush();
    });
    mutationObserver.observe(document.body, { childList: true, subtree: true, characterData: true });
  }

  let lastLocalizedLang = null;

  function localizeChrome() {
    if (activeLanguage === "zh-CN" && lastLocalizedLang === "zh-CN") return;
    lastLocalizedLang = activeLanguage;
    mutating = true;
    try {
      if (storedTitle === null) {
        storedTitle = document.title || FALLBACK_TITLE;
      }
      document.title = activeLanguage === "en-US" ? tr(storedTitle, "en-US") : storedTitle;

      for (const id of CHROME_ELEMENT_IDS) {
        const region = document.getElementById(id);
        if (region) localizeElement(region, { cacheOriginal: true });
      }
      const modalHead = document.querySelector("#modalBackdrop .modal-head");
      if (modalHead) localizeElement(modalHead, { cacheOriginal: true });
      const legend = document.getElementById("gamepadLegend");
      if (legend) localizeElement(legend, { cacheOriginal: true });
    } finally {
      mutating = false;
    }
  }

  function setLanguage(pref, sysLang) {
    if (sysLang !== undefined && sysLang !== null && sysLang !== "") {
      systemLanguage = String(sysLang);
    }
    requestedPref = normalizePref(pref);
    activeLanguage = getEffectiveLang(requestedPref, systemLanguage);

    if (document.documentElement) document.documentElement.lang = activeLanguage;
    if (document.body) document.body.dataset.lang = activeLanguage;

    localizeChrome();
    syncLiveObserver();
    return activeLanguage;
  }

  window.HD_I18N = {
    normalizePref,
    getEffectiveLang,
    getLang: () => activeLanguage,
    getPref: () => requestedPref,
    getSystemLang: () => systemLanguage,
    setLanguage,
    tr,
    localizeElement,
    localizeChrome
  };
})();
