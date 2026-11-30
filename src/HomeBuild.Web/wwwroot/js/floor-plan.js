// C5 Lab 7: upload a floor plan straight to S3 with the API's pre-signed POST, then ask the API to check and move it.
const form = document.querySelector("[data-floor-plan]");
if (form) {
  form.addEventListener("submit", async (e) => {
    e.preventDefault();
    const status = form.querySelector("[data-status]");
    const file = form.querySelector("input[type=file]").files[0];
    const token = form.querySelector("input[name=__RequestVerificationToken]").value;
    const base = form.dataset.floorPlan;
    const headers = { "RequestVerificationToken": token };
    if (!file) { status.textContent = "Choose a PDF first."; return; }

    status.textContent = "Preparing upload…";
    const presign = await fetch(`${base}/presign`, { method: "POST", headers });
    if (!presign.ok) { status.textContent = `Couldn't start the upload (${presign.status}).`; return; }
    const { url, fields, key } = await presign.json();

    // The policy's fields first, the file last (S3 ignores fields after the file).
    const body = new FormData();
    for (const [name, value] of Object.entries(fields)) body.append(name, value);
    body.append("file", file);
    status.textContent = "Uploading…";
    const upload = await fetch(url, { method: "POST", body });
    if (!upload.ok) { status.textContent = `S3 refused the upload (${upload.status}).`; return; }

    const confirm = await fetch(`${base}/confirm`, { method: "POST", headers: { ...headers, "Content-Type": "application/json" }, body: JSON.stringify({ key }) });
    status.textContent = confirm.ok ? `Floor plan saved (${(await confirm.json()).key}).` : `The API refused the file (${confirm.status}).`;
  });
}
