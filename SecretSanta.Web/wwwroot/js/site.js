window.secretSanta = {
  copyText: async text => {
    if (!navigator.clipboard || !window.isSecureContext) return false;
    try { await navigator.clipboard.writeText(text); return true; } catch { return false; }
  },
  timeZone: () => Intl.DateTimeFormat().resolvedOptions().timeZone,
  formatDateTime: value => new Date(value).toLocaleString(document.documentElement.lang || undefined),
  toLocalInput: value => {
    const d = new Date(value);
    const pad = n => String(n).padStart(2, "0");
    return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
  },
  toUtcIso: value => {
    if (!value) return null;
    const d = new Date(value);
    // Reject invalid dates and times skipped by a daylight-saving transition.
    if (!Number.isFinite(d.getTime()) || window.secretSanta.toLocalInput(d) !== value) return null;
    return d.toISOString();
  }
};

