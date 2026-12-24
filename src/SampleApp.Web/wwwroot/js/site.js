// Shared behaviour. Loaded with a nonce from the layout; no inline handlers anywhere.
(function () {
    'use strict';

    // Delete confirmation modal: a trigger button carries data-delete-url and data-delete-name.
    var modal = document.getElementById('deleteConfirmModal');
    if (!modal) {
        return;
    }

    var form = modal.querySelector('[data-delete-form]');
    var confirmButton = modal.querySelector('[data-delete-confirm]');
    var nameElement = modal.querySelector('[data-delete-name]');

    function isSameSiteRelativePath(value) {
        // Must start with a single "/" so the form can only post to this site.
        return typeof value === 'string' && value.charAt(0) === '/' && value.charAt(1) !== '/' && value.charAt(1) !== '\\';
    }

    function reset() {
        form.removeAttribute('action');
        confirmButton.disabled = true;
        nameElement.textContent = 'this item';
    }

    modal.addEventListener('show.bs.modal', function (event) {
        var trigger = event.relatedTarget;
        var url = trigger ? trigger.getAttribute('data-delete-url') : null;
        if (!isSameSiteRelativePath(url)) {
            reset();
            return;
        }

        form.setAttribute('action', url);
        nameElement.textContent = trigger.getAttribute('data-delete-name') || 'this item';
        confirmButton.disabled = false;
    });

    modal.addEventListener('hidden.bs.modal', reset);
}());
