// C5 Lab 3: open and close a native <dialog>; showModal() traps focus and closes on Escape.
export function open(dialog, titleId) {
  if (!dialog.open) dialog.showModal();
  document.getElementById(titleId)?.focus();
}

export function close(dialog) {
  if (dialog.open) dialog.close();
}
