// C10 Lab 4: upload a snag photo straight to S3 with the API's pre-signed POST, then hand the key back to the API.
for (const form of document.querySelectorAll("[data-snag-photo]")) {
  form.addEventListener("submit", async (e) => {
    e.preventDefault();
    const status = form.querySelector("[data-status]");
    const file = form.querySelector("input[type=file]").files[0];
    const token = form.querySelector("input[name=__RequestVerificationToken]").value;
    const base = form.dataset.snagPhoto;
    const headers = { "RequestVerificationToken": token, "Content-Type": "application/json" };
    if (!file) { status.textContent = "Choose a photo first."; return; }

    status.textContent = "Preparing upload…";
    const presign = await fetch(`${base}/presign`, { method: "POST", headers, body: JSON.stringify({ contentType: file.type }) });
    if (!presign.ok) { status.textContent = `Couldn't start the upload (${presign.status}).`; return; }
    const { url, fields, key } = await presign.json();

    const body = new FormData();
    for (const [name, value] of Object.entries(fields)) body.append(name, value);
    body.append("file", file); // last: S3 ignores fields after the file
    status.textContent = "Uploading…";
    const upload = await fetch(url, { method: "POST", body });
    if (!upload.ok) { status.textContent = `S3 refused the photo (${upload.status}).`; return; }

    const attach = await fetch(`${base}/attach`, { method: "POST", headers, body: JSON.stringify({ key }) });
    if (!attach.ok) { status.textContent = `The API refused the photo (${attach.status}).`; return; }
    location.reload();
  });
}
