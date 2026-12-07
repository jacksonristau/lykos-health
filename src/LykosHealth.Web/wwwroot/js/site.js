// Move focus to the error summary (or result panel) after a server round-trip,
// so screen reader and keyboard users land on what changed.
(function () {
  var el = document.querySelector('[data-autofocus]');
  if (el) { el.focus(); return; }
  var target = document.querySelector('[data-autofocus-target]');
  if (target) {
    var input = document.getElementById(target.getAttribute('data-autofocus-target'));
    if (input) input.focus();
  }
})();

// Error-summary links: focus the field itself, not just scroll to it.
document.addEventListener('click', function (e) {
  var a = e.target.closest && e.target.closest('.error-summary a[href^="#"]');
  if (!a) return;
  var field = document.getElementById(a.getAttribute('href').slice(1));
  if (field) { e.preventDefault(); field.focus(); field.scrollIntoView({ block: 'center' }); }
});
