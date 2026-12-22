import http.server,json
S={"cursor":1,"cursorCheck":1,"full":True,"timeZone":"America/New_York","items":[],"reminderTimes":[],"nextOccurrences":[],"projects":[{"id":"0199a000-0000-7000-8000-0000000000a1","name":"Grocery","parentId":None}],"contexts":[],"itemsGone":[],"projectsGone":[],"contextsGone":[]}
class H(http.server.BaseHTTPRequestHandler):
    def do_GET(s):
        ok=s.path.startswith("/api/sync"); b=json.dumps(S if ok else {}).encode()
        s.send_response(200 if ok else 404); s.send_header("Content-Type","application/json"); s.send_header("Content-Length",str(len(b))); s.end_headers(); s.wfile.write(b)
    def do_POST(s):
        b=s.rfile.read(int(s.headers.get("Content-Length") or 0)); print("POST",s.path,b.decode()[:600],flush=True)
        s.send_response(503); s.send_header("Content-Length","0"); s.end_headers()
http.server.ThreadingHTTPServer(("0.0.0.0",8001),H).serve_forever()
