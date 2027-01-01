#!/usr/bin/env python3
"""Cross-build only. Combine Windows App SDK registrations with Luma's app manifest."""
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

if __name__ == '__main__':
    _, sdk, app, output = sys.argv[sys.argv.index('-manifest'):]
    assert output.startswith('-out:')
    for _, (prefix, uri) in ET.iterparse(sdk, events=('start-ns',)):
        ET.register_namespace(prefix, uri)
    tree = ET.parse(app)
    tree.getroot().extend(ET.parse(sdk).getroot())
    tree.write(Path(output[5:]), encoding='utf-8', xml_declaration=True)
