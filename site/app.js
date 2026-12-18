(function () {
  'use strict';

  const REPO = 'RamiHendi/RH-Cleaner';
  const FALLBACK_VERSION = 'v3.0.0';
  let activeVersionTag = FALLBACK_VERSION;

  function parseSemVer(tag) {
    if (typeof tag !== 'string') return null;
    let clean = tag.trim();
    if (clean.startsWith('v') || clean.startsWith('V')) clean = clean.slice(1);
    const sep = clean.search(/[-+]/);
    if (sep >= 0) clean = clean.slice(0, sep);
    const parts = clean.split('.').map((n) => Number.parseInt(n, 10));
    if (!parts.length || parts.some((n) => Number.isNaN(n) || n < 0)) return null;
    return [parts[0] || 0, parts[1] || 0, parts[2] || 0];
  }

  function compareSemVer(a, b) {
    for (let i = 0; i < 3; i++) {
      if (a[i] !== b[i]) return a[i] - b[i];
    }
    return 0;
  }

  // Exact 24 built-in protected creative apps from TargetCatalog.cs
  const BUILTIN_APPS = [
    'Blender', '3ds Max', 'Maya', 'Houdini FX', 'Houdini Core', 'Cinema 4D',
    'ZBrush', 'Substance 3D Painter', 'Substance 3D Designer', 'Unreal Engine 5', 'Unreal Engine 4', 'Unity Editor',
    'Premiere Pro', 'After Effects', 'DaVinci Resolve', 'Photoshop', 'Illustrator', 'InDesign',
    'CorelDRAW', 'Reaper', 'Fusion 360', 'SolidWorks', 'AutoCAD', 'Revit'
  ];

  // Sample categories mirroring MainViewModel.cs & real Windows 11 screenshot verbatim
  const INITIAL_CATEGORIES = [
    { id: 'temp', label: 'Temporary & Crash Files', checked: true, mb: 37.7, files: 59, oneShot: false },
    { id: 'browsers', label: 'Web Browsers Cache', checked: true, mb: 412.0, files: 842, oneShot: false, guardKey: 'chrome', guardNote: 'Chrome (chrome.exe running \u2014 will skip while running)' },
    { id: 'gaming', label: 'Gaming, Creative & Driver Leftovers', checked: true, mb: 1860.0, files: 418, oneShot: false },
    { id: 'wu', label: 'Windows Update & System Cache', checked: true, mb: 2.0, files: 15, oneShot: false, guardKey: 'wuauserv', guardNote: 'Windows Update (UsoSvc service running \u2014 will skip while running)' },
    { id: 'shaders', label: 'GPU Shader Cache (Safe)', checked: true, mb: 0, files: 0, protectedShaders: 190, oneShot: false, guardKey: 'blender', guardNote: 'GPU Shaders (Blender is running \u2014 paused)' },
    { id: 'mru', label: 'Recent File History (Auto-Backed Up)', checked: true, mb: 0, files: 5, oneShot: false, dividerBelow: true, readyHint: 'Ready (auto-backed up)' },
    { id: 'dism', label: 'Deep Windows Update Cleanup (DISM \u2014 2\u20134 min)', checked: false, mb: 2400.0, files: 0, oneShot: true, readyHint: 'Takes 2\u20134 min' },
    { id: 'recycle', label: 'Empty Recycle Bin', checked: false, mb: 950.0, files: 18, oneShot: true, readyHint: 'Ready' }
  ];

  // Sample shader age buckets for the NTFS 30/90-day explorer
  const SHADER_BUCKETS = [
    { age: '4 days', ageDays: 4, label: 'Active game shaders compiled this week' },
    { age: '22 days', ageDays: 22, label: 'Blender & Unreal viewport pipelines' },
    { age: '45 days', ageDays: 45, label: 'Game played last month (unmodified cache)' },
    { age: '112 days', ageDays: 112, label: 'Orphaned cache from uninstalled GPU driver' },
    { age: 'Corrupt', ageDays: -1, label: 'Invalid or future file timestamp (protected)' }
  ];

  const simState = {
    guards: { blender: false, chrome: true, wuauserv: true },
    categories: INITIAL_CATEGORIES.map((c) => Object.assign({}, c)),
    phase: 'idle' // idle | scanned | cleaned
  };

  let simTimer = null;
  let copyTimer = null;
  let lastLightboxTrigger = null;
  let lastModalTrigger = null;

  // Persistent DOM references so updates preserve keyboard focus and CSS transitions
  const simRowRefs = new Map();
  const bucketCardRefs = [];

  function formatMb(mb) {
    if (mb >= 1024) return (mb / 1024).toFixed(1) + ' GB';
    if (mb > 0) return mb.toFixed(1) + ' MB';
    return '0 B';
  }

  function applyReleaseVersion(tag) {
    activeVersionTag = tag;
    document.querySelectorAll('[data-version-tag]').forEach((el) => {
      el.textContent = tag;
    });
    document.title = 'RH-Cleaner ' + tag + ' \u2014 Safe Windows Cleaner for Artists & Gamers';
  }

  function renderProtectedApps() {
    const list = document.getElementById('protected-apps-list');
    if (!list) return;
    list.innerHTML = BUILTIN_APPS.map((name) => '<li>' + name + '</li>').join('');
  }

  function mountSimulatorRows() {
    const container = document.getElementById('sim-categories');
    if (!container) return;

    const fragment = document.createDocumentFragment();
    simState.categories.forEach((cat) => {
      const row = document.createElement('div');
      row.className = 'sim-row' + (cat.dividerBelow ? ' sim-row-divider' : '');
      row.setAttribute('role', 'listitem');

      const label = document.createElement('label');
      label.className = 'sim-check';

      const input = document.createElement('input');
      input.type = 'checkbox';
      input.checked = cat.checked;
      input.setAttribute('data-cat', cat.id);

      const text = document.createElement('span');
      text.textContent = cat.label;

      label.appendChild(input);
      label.appendChild(text);

      const meta = document.createElement('span');
      meta.className = 'sim-meta';

      row.appendChild(label);
      row.appendChild(meta);
      fragment.appendChild(row);

      simRowRefs.set(cat.id, { input, meta });
    });

    container.textContent = '';
    container.appendChild(fragment);
  }

  function updateSimulatorRows() {
    simState.categories.forEach((cat) => {
      const refs = simRowRefs.get(cat.id);
      if (!refs) return;

      refs.input.checked = cat.checked;

      const guarded = Boolean(cat.guardKey && simState.guards[cat.guardKey]);
      let metaText = cat.readyHint || 'Ready';
      let stateClass = '';

      if (simState.phase === 'idle') {
        metaText = cat.checked ? (cat.readyHint || '') : (cat.readyHint || '');
      } else if (simState.phase === 'scanned') {
        if (!cat.checked) {
          metaText = 'Not selected';
        } else if (cat.id === 'shaders') {
          metaText = guarded ? 'Skipped (Blender running)' : '90-day safe window (190 protected)';
          stateClass = 'is-protected';
        } else if (cat.id === 'mru') {
          metaText = 'Ready (auto-backed up)';
        } else if (cat.id === 'dism') {
          metaText = 'Ready (frees 1\u20135 GB typically)';
        } else if (guarded && cat.id === 'browsers') {
          metaText = '~0 B \u00B7 0 files';
        } else {
          metaText = '~' + formatMb(cat.mb) + ' \u00B7 ' + cat.files.toLocaleString() + ' files';
          if (cat.mb > 0) stateClass = 'is-reclaimable';
        }
      } else if (simState.phase === 'cleaned') {
        if (!cat.checked) {
          metaText = 'Not selected';
        } else if (cat.id === 'shaders') {
          metaText = guarded ? 'Skipped (Blender running)' : '190 protected \u00B7 0 deleted';
          stateClass = 'is-protected';
        } else if (cat.id === 'mru') {
          metaText = 'Backed up & cleared';
          stateClass = 'is-cleaned';
        } else if (cat.id === 'dism') {
          metaText = 'WinSxS cleaned';
          stateClass = 'is-cleaned';
        } else if (guarded && cat.id === 'browsers') {
          metaText = 'Skipped (running)';
        } else {
          metaText = 'Freed ' + formatMb(cat.mb);
          if (cat.mb > 0) stateClass = 'is-cleaned';
        }
      }

      refs.meta.textContent = metaText;
      refs.meta.className = stateClass ? 'sim-meta ' + stateClass : 'sim-meta';
    });
  }

  function setProgress(percent, statusText, isSuccess) {
    const fill = document.getElementById('sim-progress-fill');
    const bar = document.getElementById('sim-progressbar');
    const status = document.getElementById('sim-status');
    const clamped = Math.max(0, Math.min(100, percent));

    if (fill) {
      fill.style.transform = 'scaleX(' + (clamped / 100) + ')';
      fill.classList.toggle('is-success', Boolean(isSuccess));
    }
    if (bar) bar.setAttribute('aria-valuenow', String(clamped));
    if (status && statusText) {
      status.textContent = statusText;
      status.classList.toggle('is-success', Boolean(isSuccess));
    }
  }

  function cancelPendingSimulation() {
    if (simTimer) {
      clearTimeout(simTimer);
      simTimer = null;
    }
  }

  function runSimulation(mode) {
    cancelPendingSimulation();

    setProgress(28, mode === 'scan' ? 'Scanning selected targets...' : 'Cleaning safely with reparse-point & process guards...', false);

    simTimer = setTimeout(() => {
      setProgress(74, mode === 'scan' ? 'Checking running apps and NTFS shader window...' : 'Running automatic DNS Flush & Smart SSD TRIM...', false);

      simTimer = setTimeout(() => {
        simTimer = null;
        simState.phase = mode === 'scan' ? 'scanned' : 'cleaned';
        updateSimulatorRows();

        let totalMb = 0;
        let totalFiles = 0;
        const notes = [];

        simState.categories.forEach((cat) => {
          if (!cat.checked) return;
          const guarded = Boolean(cat.guardKey && simState.guards[cat.guardKey]);
          if (guarded) {
            notes.push('  \u2022 ' + cat.guardNote);
            if (cat.id === 'browsers' || cat.id === 'shaders') return;
          }
          totalMb += cat.mb;
          totalFiles += cat.files;
        });

        const reportEl = document.getElementById('sim-report');
        if (mode === 'scan') {
          setProgress(100, 'Scan complete \u2014 ' + formatMb(totalMb) + ' (' + totalFiles.toLocaleString() + ' items) ready to clean.', true);
          const lines = [
            '=== PREVIEW SCAN COMPLETE (' + activeVersionTag + ' sample) ===',
            'Estimated reclaimable : ' + formatMb(totalMb),
            'Files / items found   : ' + totalFiles.toLocaleString(),
            '',
            'GPU Shader Protection : ' + (simState.guards.blender ? 'Skipped (Blender is running)' : '90-day adaptive window (190 files kept safe)')
          ];
          if (notes.length) {
            lines.push('', 'Safety notes:');
            notes.forEach((n) => lines.push(n));
          }
          lines.push('', 'Review the estimates above, then click "Start Cleaning" to free this space safely.');
          if (reportEl) reportEl.textContent = lines.join('\n');
        } else {
          setProgress(100, 'Cleanup complete \u2014 ' + formatMb(totalMb) + ' freed (' + totalFiles.toLocaleString() + ' deleted).', true);
          const lines = [
            '=== CLEANUP COMPLETE (' + activeVersionTag + ' sample) ===',
            'Space freed           : ' + formatMb(totalMb),
            'Files / items deleted : ' + totalFiles.toLocaleString(),
            'GPU Shader Protection : ' + (simState.guards.blender ? 'Skipped (Blender is running)' : '90-day adaptive window (190 files kept safe)'),
            'Registry MRU Backup   : Saved (latest 5 backups retained)',
            'Post-Clean Optimizers : DNS Flush OK | SSD TRIM completed'
          ];
          if (notes.length) {
            lines.push('', 'Safety notes:');
            notes.forEach((n) => lines.push(n));
          }
          if (reportEl) reportEl.textContent = lines.join('\n');
        }
      }, 220);
    }, 180);
  }

  function wireSimulator() {
    const list = document.getElementById('sim-categories');
    if (list) {
      list.addEventListener('change', (e) => {
        const input = e.target;
        if (!(input instanceof HTMLInputElement)) return;
        const id = input.getAttribute('data-cat');
        const cat = simState.categories.find((c) => c.id === id);
        if (cat) {
          cancelPendingSimulation();
          cat.checked = input.checked;
          if (simState.phase !== 'idle') {
            simState.phase = 'idle';
            setProgress(0, 'Selection updated \u2014 click Scan (Preview) or Start Cleaning.', false);
            updateSimulatorRows();
          }
        }
      });
    }

    const guardButtons = [
      { id: 'guard-blender', key: 'blender' },
      { id: 'guard-chrome', key: 'chrome' },
      { id: 'guard-wuauserv', key: 'wuauserv' }
    ];

    guardButtons.forEach((g) => {
      const btn = document.getElementById(g.id);
      if (!btn) return;
      btn.addEventListener('click', () => {
        simState.guards[g.key] = !simState.guards[g.key];
        btn.setAttribute('aria-pressed', String(simState.guards[g.key]));
        if (simState.phase !== 'idle') {
          runSimulation(simState.phase === 'scanned' ? 'scan' : 'clean');
        } else {
          updateSimulatorRows();
        }
      });
    });

    const scanBtn = document.getElementById('sim-scan');
    const cleanBtn = document.getElementById('sim-clean');
    const resetBtn = document.getElementById('sim-reset');

    if (scanBtn) scanBtn.addEventListener('click', () => runSimulation('scan'));
    if (cleanBtn) cleanBtn.addEventListener('click', () => runSimulation('clean'));
    if (resetBtn) {
      resetBtn.addEventListener('click', () => {
        cancelPendingSimulation();
        simState.phase = 'idle';
        simState.guards = { blender: false, chrome: true, wuauserv: true };
        simState.categories = INITIAL_CATEGORIES.map((c) => Object.assign({}, c));
        guardButtons.forEach((g) => {
          const btn = document.getElementById(g.id);
          if (btn) btn.setAttribute('aria-pressed', String(simState.guards[g.key]));
        });
        const weekly = document.getElementById('sim-weekly');
        if (weekly instanceof HTMLInputElement) weekly.checked = false;
        setProgress(0, 'Ready \u2014 auto-runs DNS Flush & SSD TRIM safely.', false);
        const reportEl = document.getElementById('sim-report');
        if (reportEl) {
          reportEl.textContent = 'Click "Scan (Preview)" to see how much space can be safely freed,\nor click "Start Cleaning" to clean now.\n\nBuilt-in protection guards 24 creative apps and active game shaders (30\u201390 days).';
        }
        updateSimulatorRows();
      });
    }

    // In-simulator Protected Apps & Games modal overlay
    const openModalBtn = document.getElementById('sim-open-protected');
    const modal = document.getElementById('sim-protected-modal');
    const closeBtn = document.getElementById('sim-modal-close');
    const closeX = document.getElementById('sim-modal-close-x');

    function openSimModal() {
      if (!modal) return;
      lastModalTrigger = document.activeElement;
      modal.hidden = false;
      requestAnimationFrame(() => modal.classList.add('is-open'));
      if (closeBtn) closeBtn.focus();
    }

    function closeSimModal() {
      if (!modal || modal.hidden) return;
      modal.classList.remove('is-open');
      setTimeout(() => {
        if (!modal.classList.contains('is-open')) modal.hidden = true;
      }, 190);
      if (lastModalTrigger instanceof HTMLElement) lastModalTrigger.focus();
    }

    if (openModalBtn) openModalBtn.addEventListener('click', openSimModal);
    if (closeBtn) closeBtn.addEventListener('click', closeSimModal);
    if (closeX) closeX.addEventListener('click', closeSimModal);
    if (modal) {
      modal.addEventListener('click', (e) => {
        if (e.target === modal) closeSimModal();
      });
    }

    document.addEventListener('keydown', (e) => {
      if (e.key === 'Escape' && modal && !modal.hidden) closeSimModal();
    });
  }

  function wireLightbox() {
    const lightbox = document.getElementById('lightbox');
    const img = document.getElementById('lightbox-img');
    const caption = document.getElementById('lightbox-caption');
    const closeBtn = document.getElementById('lightbox-close');

    function openLightbox(src, cap, trigger) {
      if (!lightbox || !img) return;
      lastLightboxTrigger = trigger;
      img.setAttribute('src', src);
      img.setAttribute('alt', cap || 'RH-Cleaner screenshot');
      if (caption) caption.textContent = cap || '';
      lightbox.hidden = false;
      requestAnimationFrame(() => lightbox.classList.add('is-open'));
      if (closeBtn) closeBtn.focus();
    }

    function closeLightbox() {
      if (!lightbox || lightbox.hidden) return;
      lightbox.classList.remove('is-open');
      setTimeout(() => {
        if (!lightbox.classList.contains('is-open')) lightbox.hidden = true;
      }, 210);
      if (lastLightboxTrigger instanceof HTMLElement) lastLightboxTrigger.focus();
    }

    document.querySelectorAll('[data-lightbox-src]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const src = btn.getAttribute('data-lightbox-src');
        const cap = btn.getAttribute('data-lightbox-caption');
        if (src) openLightbox(src, cap, btn);
      });
    });

    if (closeBtn) closeBtn.addEventListener('click', closeLightbox);
    if (lightbox) {
      lightbox.addEventListener('click', (e) => {
        if (e.target === lightbox) closeLightbox();
      });
    }

    document.addEventListener('keydown', (e) => {
      if (e.key === 'Escape' && lightbox && !lightbox.hidden) closeLightbox();
    });
  }

  function mountShaderExplorer() {
    const grid = document.getElementById('shader-buckets');
    if (!grid) return;

    const fragment = document.createDocumentFragment();
    SHADER_BUCKETS.forEach((b) => {
      const card = document.createElement('div');
      card.className = 'bucket-card';

      const age = document.createElement('div');
      age.className = 'bucket-age';
      age.textContent = b.age;

      const label = document.createElement('div');
      label.className = 'bucket-label';
      label.textContent = b.label;

      const verdict = document.createElement('div');
      verdict.className = 'bucket-verdict';

      card.appendChild(age);
      card.appendChild(label);
      card.appendChild(verdict);
      fragment.appendChild(card);

      bucketCardRefs.push({ bucket: b, card, verdict });
    });

    grid.textContent = '';
    grid.appendChild(fragment);
  }

  function updateShaderExplorer(windowDays) {
    const note = document.getElementById('ntfs-explanation');
    if (note) {
      note.textContent = windowDays === 90
        ? 'Default on Windows 10/11 drives larger than 128 GB: NTFS does not update LastAccessTime on read, so RH-Cleaner widens protection to 90 days.'
        : 'When NTFS LastAccessTime tracking is enabled (0 or 0x80000000), RH-Cleaner protects shaders touched in the last 30 days and cleans older orphans.';
    }

    bucketCardRefs.forEach(({ bucket, card, verdict }) => {
      const isProtected = bucket.ageDays < 0 || bucket.ageDays <= windowDays;
      card.classList.toggle('is-protected', isProtected);
      verdict.className = 'bucket-verdict ' + (isProtected ? 'verdict-protected' : 'verdict-clean');
      verdict.textContent = isProtected ? 'Protected (kept)' : 'Eligible to clean';
    });
  }

  function wireShaderExplorer() {
    const mode90 = document.getElementById('mode-90');
    const mode30 = document.getElementById('mode-30');
    const seg = mode90 ? mode90.parentElement : null;

    function selectMode(days) {
      if (mode90) {
        mode90.classList.toggle('is-active', days === 90);
        mode90.setAttribute('aria-selected', String(days === 90));
      }
      if (mode30) {
        mode30.classList.toggle('is-active', days === 30);
        mode30.setAttribute('aria-selected', String(days === 30));
      }
      if (seg) seg.classList.toggle('is-right', days === 30);
      updateShaderExplorer(days);
    }

    if (mode90) mode90.addEventListener('click', () => selectMode(90));
    if (mode30) mode30.addEventListener('click', () => selectMode(30));
    selectMode(90);
  }

  function wireCopyCli() {
    const btn = document.getElementById('copy-cli');
    if (!btn) return;
    btn.addEventListener('click', async () => {
      const cmd = btn.getAttribute('data-cmd') || 'RH-Cleaner.exe --silent';
      if (copyTimer) {
        clearTimeout(copyTimer);
        copyTimer = null;
      }
      try {
        await navigator.clipboard.writeText(cmd);
        btn.textContent = 'Copied';
        copyTimer = setTimeout(() => {
          copyTimer = null;
          btn.textContent = 'Copy CLI command';
        }, 1800);
      } catch {
        btn.textContent = cmd;
      }
    });
  }

  async function hydrateLatestGitHubRelease() {
    try {
      const res = await fetch('https://api.github.com/repos/' + REPO + '/releases/latest', {
        headers: { Accept: 'application/vnd.github+json' }
      });
      if (!res.ok) return;
      const data = await res.json();
      if (!data || data.draft || data.prerelease || typeof data.tag_name !== 'string') return;

      const raw = data.tag_name.trim();
      const tag = (raw.startsWith('v') || raw.startsWith('V')) ? 'v' + raw.slice(1) : 'v' + raw;

      // Never downgrade the v3.0.0 site if GitHub still only has an older release (e.g. v2.2)
      const remoteVer = parseSemVer(tag);
      const minVer = parseSemVer(FALLBACK_VERSION);
      if (!remoteVer || !minVer || compareSemVer(remoteVer, minVer) < 0) {
        return;
      }

      applyReleaseVersion(tag);

      const assets = Array.isArray(data.assets) ? data.assets : [];
      const standalone = assets.find((a) => /Standalone-x64\.zip$/i.test(a.name || ''));
      const lite = assets.find((a) => /Lite-x64\.zip$/i.test(a.name || ''));

      const setHref = (id, url) => {
        const el = document.getElementById(id);
        if (el && typeof url === 'string' && url.startsWith('https://github.com/')) {
          el.setAttribute('href', url);
        }
      };

      if (standalone && standalone.browser_download_url) {
        setHref('hero-download-standalone', standalone.browser_download_url);
        setHref('dl-standalone', standalone.browser_download_url);
      } else if (data.html_url) {
        setHref('hero-download-standalone', data.html_url);
        setHref('dl-standalone', data.html_url);
      }

      if (lite && lite.browser_download_url) {
        setHref('dl-lite', lite.browser_download_url);
      } else if (data.html_url) {
        setHref('dl-lite', data.html_url);
      }
    } catch {
      // Fall back silently to FALLBACK_VERSION
    }
  }

  applyReleaseVersion(FALLBACK_VERSION);
  renderProtectedApps();
  mountSimulatorRows();
  updateSimulatorRows();
  wireSimulator();
  wireLightbox();
  mountShaderExplorer();
  wireShaderExplorer();
  wireCopyCli();
  hydrateLatestGitHubRelease();
})();
