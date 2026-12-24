// The demo reset warning (DM-04). The server writes the reset time in UTC; this adds the
// visitor's own time, and counts the minutes down while the page stays open. At the reset, the
// banner says it's happening now.
(() => {
  const time = document.querySelector('[data-reset-time]');
  const minutes = document.querySelector('[data-reset-minutes]');
  if (!time || !minutes) return;

  const resetAt = new Date(time.getAttribute('datetime'));
  if (Number.isNaN(resetAt.getTime())) return;

  const utc = resetAt.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', hour12: false, timeZone: 'UTC' });
  const local = resetAt.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
  time.textContent = `${local} your time (${utc} UTC)`;

  const update = () => {
    const left = Math.ceil((resetAt - Date.now()) / 60000);
    minutes.textContent = left > 1 ? `${left} minutes` : left === 1 ? '1 minute' : 'a moment';
  };
  update();
  setInterval(update, 30000);
})();
