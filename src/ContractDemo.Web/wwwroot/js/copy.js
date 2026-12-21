// Copy buttons (DM-01): <button data-copy-target="id"> copies the text of the element with that
// id. A button stays hidden where the browser has no Clipboard API (old browsers, or a page not
// served over HTTPS). If copying is blocked, the text is selected for the user to copy. A status
// element beside the button says what happened, for screen readers too (role="status").
document.querySelectorAll('[data-copy-target]').forEach((button) => {
  const target = document.getElementById(button.dataset.copyTarget);
  const status = button.parentElement.querySelector('[data-copy-status]');
  if (!target || !navigator.clipboard) return;

  let timer;
  const say = (message) => {
    if (!status) return;
    status.textContent = message;
    clearTimeout(timer);
    timer = setTimeout(() => { status.textContent = ''; }, 4000);
  };

  // Selects the text, so it can be copied with the older command, or by the user if that fails.
  const select = () => {
    const range = document.createRange();
    range.selectNodeContents(target);
    const selection = window.getSelection();
    selection.removeAllRanges();
    selection.addRange(range);
  };

  button.hidden = false;
  button.addEventListener('click', async () => {
    try {
      await navigator.clipboard.writeText(target.textContent.trim());
      say('Copied');
      return;
    } catch {
      // Blocked (a browser setting, or an embedded browser): fall back below.
    }
    select();
    let copied = false;
    try {
      copied = document.execCommand('copy');
    } catch {
      copied = false;
    }
    say(copied ? 'Copied' : 'Selected: press Ctrl+C (⌘C on a Mac) to copy.');
  });
});
