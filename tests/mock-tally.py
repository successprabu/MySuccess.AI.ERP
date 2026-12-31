from http.server import BaseHTTPRequestHandler, HTTPServer
import xml.etree.ElementTree as ET

class Handler(BaseHTTPRequestHandler):
    def do_POST(self):
        root = ET.fromstring(self.rfile.read(int(self.headers['Content-Length'])))
        assert root.findtext('HEADER/TALLYREQUEST') == 'Export'
        assert root.findtext('.//SVCURRENTCOMPANY') == 'Fictional Pilot'
        kind = root.findtext('.//COLLECTION/TYPE')
        assert kind in ('StockItem', 'Ledger')
        row = ('<STOCKITEM NAME="Bolt"><GUID>P1</GUID><BASEUNITS>Nos</BASEUNITS>'
               '<CLOSINGBALANCE>600 Nos</CLOSINGBALANCE></STOCKITEM>' if kind == 'StockItem'
               else '<LEDGER NAME="Buyer"><GUID>C1</GUID><PARENT>Sundry Debtors</PARENT></LEDGER>')
        body = ('<ENVELOPE><HEADER><STATUS>1</STATUS></HEADER><BODY><DATA><COLLECTION>' +
                row + '</COLLECTION></DATA></BODY></ENVELOPE>').encode()
        self.send_response(200)
        self.send_header('Content-Type','text/xml')
        self.send_header('Content-Length',str(len(body)))
        self.end_headers()
        self.wfile.write(body)

HTTPServer(('127.0.0.1', 19000), Handler).serve_forever()
