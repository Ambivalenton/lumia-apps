/* Reading view: keeps only the article. Called by the app; "yes" when the page has one. */
(function () {
  if (window.__loReader) return;
  window.__loReader = function () {
    var article;
    try { article = new Readability(document.cloneNode(true), { charThreshold: 200 }).parse(); } catch (e) { }
    if (!article || !article.content || article.textContent.length < 200) return 'no';
    var list = document.querySelectorAll('link[rel=stylesheet],style'), i;
    for (i = 0; i < list.length; i++) list[i].parentNode.removeChild(list[i]);
    var style = document.createElement('style');
    style.textContent = 'body{margin:0 auto;padding:16px;max-width:680px;background:#fbf8f2;color:#222;font:18px/1.6 Georgia,serif}h1{font:600 26px/1.25 "Segoe UI",sans-serif}img,video{max-width:100%;height:auto}a{color:#0063b1}pre{white-space:pre-wrap}';
    document.head.appendChild(style);
    document.body.removeAttribute('class'); document.body.removeAttribute('style');
    var h = document.createElement('h1'); h.textContent = article.title || document.title;
    document.body.innerHTML = article.content;
    document.body.insertBefore(h, document.body.firstChild);
    window.scrollTo(0, 0);
    return 'yes';
  };
})();
