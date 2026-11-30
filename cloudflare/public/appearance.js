// Run before styles load to avoid a light flash when a dark preference is saved.
(() => {
  const key = 'starfleet-appearance';
  const valid = value => ['system', 'light', 'dark'].includes(value);
  const system = matchMedia('(prefers-color-scheme: dark)');
  let mode = 'system';
  try { const saved = localStorage.getItem(key); if (valid(saved)) mode = saved; } catch {}
  function apply() {
    document.documentElement.dataset.theme = mode === 'system' ? (system.matches ? 'dark' : 'light') : mode;
    document.querySelectorAll('[data-appearance]').forEach(select => { select.value = mode; });
  }
  apply();
  system.addEventListener('change', apply);
  addEventListener('storage', event => {
    if (event.key !== key && event.key !== null) return;
    mode = valid(event.newValue) ? event.newValue : 'system';
    apply();
  });
  document.addEventListener('DOMContentLoaded', () => {
    apply();
    document.querySelectorAll('[data-appearance]').forEach(select => {
      select.addEventListener('change', () => {
        if (!valid(select.value)) return;
        mode = select.value;
        try { localStorage.setItem(key, mode); } catch {}
        apply();
      });
    });
  });
})();
