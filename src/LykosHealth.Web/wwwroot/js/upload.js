// Progressive enhancement: with JS, photos upload straight to S3 via a short-lived
// presigned PUT URL. The server only ever receives the object key.
(function () {
  var wrapper = document.querySelector('[data-photo-upload]');
  if (!wrapper || !window.fetch) return;
  wrapper.hidden = false;

  var MAX_BYTES = 5 * 1024 * 1024;
  var form = document.getElementById('report-form');
  var fileInput = document.getElementById('photo');
  var keyInput = document.getElementById('Input_PhotoKey');
  var status = document.getElementById('photo-status');
  var submit = form.querySelector('button[type="submit"]');
  var token = form.querySelector('input[name="__RequestVerificationToken"]').value;
  var uploading = false;

  function setStatus(text, state) {
    status.textContent = text;
    status.setAttribute('data-state', state || '');
    fileInput.setAttribute('aria-invalid', state === 'error' ? 'true' : 'false');
  }

  fileInput.addEventListener('change', async function () {
    keyInput.value = '';
    var file = fileInput.files && fileInput.files[0];
    if (!file) { setStatus(''); return; }
    if (file.type !== 'image/jpeg' && file.type !== 'image/png') {
      setStatus('Error: choose a JPEG or PNG image.', 'error'); fileInput.value = ''; return;
    }
    if (file.size > MAX_BYTES) {
      setStatus('Error: the photo must be 5 MB or smaller.', 'error'); fileInput.value = ''; return;
    }

    uploading = true; submit.disabled = true;
    setStatus('Uploading photo…', 'busy');
    try {
      var body = new URLSearchParams({ contentType: file.type });
      var res = await fetch('?handler=Presign', {
        method: 'POST', body: body, credentials: 'same-origin',
        headers: { 'RequestVerificationToken': token }
      });
      if (!res.ok) throw new Error('presign ' + res.status);
      var p = await res.json();

      var put = await fetch(p.url, { method: 'PUT', body: file, headers: { 'Content-Type': p.contentType } });
      if (!put.ok) throw new Error('upload ' + put.status);

      keyInput.value = p.key;
      setStatus('Photo attached: ' + file.name, 'done');
    } catch (err) {
      fileInput.value = '';
      setStatus('Error: the photo could not be uploaded. You can submit without it or try again.', 'error');
    } finally {
      uploading = false; submit.disabled = false;
    }
  });

  form.addEventListener('submit', function (e) { if (uploading) e.preventDefault(); });
})();
