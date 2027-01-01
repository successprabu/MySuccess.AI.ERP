from pathlib import Path
from http.server import BaseHTTPRequestHandler, HTTPServer
import xml.etree.ElementTree as ET

class Handler(BaseHTTPRequestHandler):
    def do_POST(self):
        root = ET.fromstring(self.rfile.read(int(self.headers['Content-Length'])))
        assert root.findtext('HEADER/TALLYREQUEST') == 'Export'
        assert root.findtext('.//SVCURRENTCOMPANY') == 'Fictional Pilot'
        kind = root.findtext('.//COLLECTION/TYPE')
        assert kind in ('StockItem', 'Ledger', 'Voucher', 'Bill')
        if root.findtext('HEADER/ID') in ('MySuccessProducts', 'MySuccessCustomers'):
            assert 'GUID' in [m.text for m in root.findall('.//COLLECTION/NATIVEMETHOD')]
        row = ('<STOCKITEM NAME="Bolt"><GUID>P1</GUID><BASEUNITS>Nos</BASEUNITS>'
               '<CLOSINGBALANCE>600 Nos</CLOSINGBALANCE><STANDARDPRICELIST.LIST><RATE>80/Nos</RATE></STANDARDPRICELIST.LIST></STOCKITEM>' if kind == 'StockItem'
               else '<LEDGER NAME="Buyer"><GUID>C1</GUID><PARENT>Sundry Debtors</PARENT></LEDGER>')
        if kind == 'StockItem':
            first = row + row.replace('Bolt','Cable').replace('P1','P2')
            row = row.replace('Bolt','Wire').replace('P1','P3')
            alternate = root.findtext('.//COLLECTION/COMPUTE') or ''
            if alternate:
                first = first.replace('</STOCKITEM>', '<MSERPCLOSING>600 Nos Dr</MSERPCLOSING></STOCKITEM>')
            row = first + row.replace('<CLOSINGBALANCE>600 Nos</CLOSINGBALANCE>',
                              '<MSERPCLOSING>600 Nos</MSERPCLOSING>' if '$$String:$ClosingBalance' in alternate else '')
            row += '<STOCKITEM NAME="Unknown"><GUID>P4</GUID><BASEUNITS>Nos</BASEUNITS></STOCKITEM>'
            if alternate:
                row = row.replace('<GUID>P4</GUID>', '<GUID>P4</GUID><MSERPCLOSING>unavailable</MSERPCLOSING>')
        if kind == 'Ledger' and root.findtext('HEADER/ID') == 'MySuccessLedgerExport':
            row = ''.join(f'<LEDGER NAME="{name}"><GUID>{key}</GUID><ALTERID>2</ALTERID><PARENT>{group}</PARENT><OPENINGBALANCE>0</OPENINGBALANCE><CLOSINGBALANCE>{amount}</CLOSINGBALANCE></LEDGER>'
                          for name,key,group,amount in [('Buyer','C1','Sundry Debtors',-50),('Sales','S1','Sales Accounts',50),('Vendor','V1','Sundry Creditors','')])
        if kind == 'Voucher':
            row = ('<VOUCHER><GUID>sale1</GUID><ALTERID>1</ALTERID><DATE>20250401</DATE><VOUCHERTYPENAME>Sales</VOUCHERTYPENAME>'
                   '<UDF:CUSTOM>ignore</UDF:CUSTOM><ALLLEDGERENTRIES.LIST><LEDGERNAME>Buyer</LEDGERNAME><AMOUNT>-50</AMOUNT></ALLLEDGERENTRIES.LIST>'
                   '<ALLLEDGERENTRIES.LIST><LEDGERNAME>Sales</LEDGERNAME><AMOUNT>50</AMOUNT></ALLLEDGERENTRIES.LIST></VOUCHER>')
        if kind == 'Bill':
            row = '<BILL><NAME>INV1</NAME><LEDGERNAME>Buyer</LEDGERNAME><BILLDATE>20250401</BILLDATE><CLOSINGBALANCE>-50</CLOSINGBALANCE></BILL>'
        if Path('change.fixture').exists():
            if kind == 'StockItem':
                row = row.replace('600 Nos</CLOSINGBALANCE>', '575 Nos</CLOSINGBALANCE>',1)
            if kind == 'Voucher':
                row = row.replace('<VOUCHER>','<VOUCHER><ISCANCELLED>Yes</ISCANCELLED>').replace('<ALTERID>1','<ALTERID>2')
        body = ('<ENVELOPE><HEADER><STATUS>1</STATUS></HEADER><BODY><DESC><CMPINFO><LEDGER>3</LEDGER><STOCKITEM>1</STOCKITEM></CMPINFO></DESC><DATA><COLLECTION>' +
                row + '</COLLECTION></DATA></BODY></ENVELOPE>').encode()
        self.send_response(200)
        self.send_header('Content-Type','text/xml')
        self.send_header('Content-Length',str(len(body)))
        self.end_headers()
        self.wfile.write(body)

HTTPServer(('127.0.0.1', 19000), Handler).serve_forever()
