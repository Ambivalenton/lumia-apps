"""Stands in for www.bing.com and shows what Windows' own search app asks for and which pages it accepts.

Each test page belongs to one letter, because the emulator types by tapping on the keyboard.
"""
import re
import sys
import urllib.parse
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

DUCK = 'https://html.duckduckgo.com/html/?q=wikipedia'
PAGE = '''<!DOCTYPE html><html><head><title>{title}</title><meta name="viewport" content="width=device-width">{head}</head>
<body {body}><h1>{title}</h1><p><a href="https://de.m.wikipedia.org/wiki/Lumia">Wikipedia</a></p><p><a href="{duck}">DuckDuckGo</a></p></body></html>'''
PIVOT = {'head': '<meta name="bing-pivot" content="Web">', 'body': 'data-pivot="Web"'}


def log(text):
    print(text, flush=True)


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *_):
        pass

    def page(self, title, head='', body=''):
        self.answer(200, PAGE.format(title=title, head=head, body=body, duck=DUCK).encode())

    def answer(self, status, data=b'', **headers):
        self.send_response(status)
        for name, value in {'Content-Type': 'text/html; charset=utf-8', 'Content-Length': str(len(data)), **headers}.items():
            self.send_header(name, value)
        self.end_headers()
        self.wfile.write(data)

    def bing(self):
        request = urllib.request.Request('https://www.bing.com' + self.path)
        for name in ('User-Agent', 'Accept', 'Accept-Language'):
            if self.headers[name]:
                request.add_header(name, self.headers[name])
        with urllib.request.urlopen(request, timeout=30) as reply:
            data = reply.read()
        text = data.decode('utf-8', 'replace')
        log(f'@bing {len(data)} bytes, pivots: {re.findall(r"<[^>]*(?:data-pivot|bing-)[^>]*>", text)[:20]}')
        self.answer(200, data)

    def do_GET(self):
        log(f'@request {self.command} {self.path}')
        for name, value in self.headers.items():
            log(f'@header   {name}: {value}')
        url = urllib.parse.urlsplit(self.path)
        letter = urllib.parse.parse_qs(url.query).get('q', [''])[0].strip().lower()
        try:
            if letter == 'q':
                self.page('Plain page')
            elif letter == 'w':
                self.page('Page with pivot', **PIVOT)
            elif letter == 'e':
                self.answer(302, Location=DUCK)
            elif letter == 'r':
                self.page('Page that moves on', PIVOT['head'] + f'<script>onload=function(){{setTimeout(function(){{location.replace("{DUCK}")}},1500)}}</script>', PIVOT['body'])
            elif letter == 't':
                self.bing()
            else:
                self.answer(404)
        except Exception as error:
            log(f'@error {error!r}')

    do_POST = do_HEAD = do_GET


ThreadingHTTPServer(('', int(sys.argv[1])), Handler).serve_forever()
