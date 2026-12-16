// Keep the navigation independent of the paged submissions and spreadsheet lists.
export function createReviewBadge(api) {
  const badge = document.querySelector('#review-count');
  const description = document.querySelector('#review-count-description');
  let signedIn = false, pending, timer;

  function show(count) {
    const label = Number.isSafeInteger(count) && count > 0 ? String(count) : '';
    if (badge.textContent === label) return;
    badge.hidden = !label;
    badge.textContent = label;
    description.textContent = label ? `${label} ${count === 1 ? 'item' : 'items'} awaiting your review` : '';
    badge.title = description.textContent;
  }

  async function refresh() {
    pending?.abort();
    if (!signedIn || document.hidden) return;
    const request = pending = new AbortController();
    try {
      const {count} = await api('/api/proposals/review-count', 'GET', undefined, request.signal);
      if (!request.signal.aborted) show(count);
    } catch {
      // A stale count is misleading. Retry quietly on the next refresh.
      if (!request.signal.aborted) show(0);
    } finally {
      if (pending === request) pending = null;
    }
  }

  function setMember(member) {
    signedIn = !!member;
    clearInterval(timer);
    show(0);
    if (signedIn) timer = setInterval(refresh, 60_000);
    refresh();
  }

  function refreshIfIdle() {
    if (!pending) refresh();
  }

  document.addEventListener('visibilitychange', refresh);
  window.addEventListener('focus', refreshIfIdle);
  return {setMember, refresh, refreshIfIdle};
}
