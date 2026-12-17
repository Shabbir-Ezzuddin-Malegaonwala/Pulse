// Refreshes the dashboard in place. Kept in a file rather than inline so that the Content Security
// Policy can forbid inline script outright: with no 'unsafe-inline', an injected <script> cannot run
// even if one ever reaches the page.
(function () {
  var live = document.getElementById('live');

  if (!live) {
    return;
  }

  async function refresh() {
    if (document.hidden) {
      return;
    }

    var response = await fetch(location.pathname.replace(/\/$/, '') + '/fragment');

    if (response.ok) {
      live.classList.remove('stagger');
      live.innerHTML = await response.text();
    }
  }

  setInterval(refresh, 10000);
})();
