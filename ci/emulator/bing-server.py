"""Stands in for www.bing.com and shows what Windows' own search app asks for and which pages it accepts.

Each test page belongs to one letter, because the emulator types by tapping on the keyboard.
"""
import sys
import urllib.parse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

DUCK = 'https://html.duckduckgo.com/html/?q=wikipedia'
VERSION = '<meta name="bing-version" content="1.0"/>'
PIVOT = '<meta name="bing-pivot" content="Web"/>'
MARK = 'data-pivot=\'{"Id":"Web","Text":"web"}\''
SHOW = '<script>var BMPage={ShowPivot:function(){}}</script>'
LOTSE = 'lotse:suche?q=wikipedia'
PAGE = '''<!DOCTYPE html><html><head><title>{title}</title><meta name="viewport" content="width=device-width">{head}</head>
<body><div {body}><h1>{title}</h1><p><a href="{duck}">DuckDuckGo</a></p><p><a href="{lotse}">Lotse</a></p></div></body></html>'''
SVG = '''<svg xmlns="http://www.w3.org/2000/svg" width="100%" height="100%"><foreignObject width="100%" height="100%">
<div xmlns="http://www.w3.org/1999/xhtml" {mark}>{head}<h1>SVG page</h1></div></foreignObject></svg>'''
XHTML = '<html xmlns="http://www.w3.org/1999/xhtml"><head><title>XHTML page</title>{head}</head><body {mark}><h1>XHTML page</h1></body></html>'


def go(address, wait):
    return f'<script>onload=function(){{setTimeout(function(){{location.href="{address}"}},{wait})}}</script>' if wait else f'<script>location.replace("{address}")</script>'



def log(text):
    print(text, flush=True)


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *_):
        pass

    def page(self, title, head=VERSION + PIVOT + SHOW, body=MARK):
        self.answer(200, PAGE.format(title=title, head=head, body=body, duck=DUCK, lotse=LOTSE).encode())

    def answer(self, status, data=b'', **headers):
        self.send_response(status)
        for name, value in {'Content-Type': 'text/html; charset=utf-8', 'Content-Length': str(len(data)), **headers}.items():
            self.send_header(name, value)
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        log(f'@request {self.command} {self.path}')
        for name, value in self.headers.items():
            log(f'@header   {name}: {value}')
        url = urllib.parse.urlsplit(self.path)
        letter = urllib.parse.parse_qs(url.query).get('q', [''])[0].strip().lower()
        try:
            if letter == 'q':
                self.page('Version and pivot')
            elif letter == 'w':
                self.page('Version only', VERSION, '')
            elif letter == 'e':
                self.page('To DuckDuckGo at once', VERSION + PIVOT + SHOW + go(DUCK, 0))
            elif letter == 'r':
                self.page('To DuckDuckGo later', VERSION + PIVOT + SHOW + go(DUCK, 2000))
            elif letter == 't':
                self.page('To Lotse later', VERSION + PIVOT + SHOW + go(LOTSE, 2000))
            elif letter == 'y':
                self.page('To Lotse at once', VERSION + PIVOT + SHOW + go(LOTSE, 0))
            elif letter == 'u':
                self.answer(200, XHTML.format(head=VERSION + PIVOT, mark=MARK).encode(), **{'Content-Type': 'application/xhtml+xml'})
            elif letter == 'i':
                self.answer(200, SVG.format(head=VERSION + PIVOT, mark=MARK).encode(), **{'Content-Type': 'image/svg+xml'})
            else:
                self.answer(404)
        except Exception as error:
            log(f'@error {error!r}')

    do_POST = do_HEAD = do_GET


ThreadingHTTPServer(('', int(sys.argv[1])), Handler).serve_forever()
