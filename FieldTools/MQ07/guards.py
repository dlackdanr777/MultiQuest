"""Narrow source regression checks. No claim about dispatcher/runtime UI."""
import re
import xml.etree.ElementTree as ET

def inspect(root):
    app=root/"MultiQuest-Management"
    view=ET.parse(app/"MainWindow.xaml")
    runs=[e.attrib.get("Text","") for e in view.iter() if e.tag.endswith("}Run")
          and "DisplayNumber" in e.attrib.get("Text","")]
    if not runs or not all(re.search(r"\bMode\s*=\s*OneWay\b",x) for x in runs):
        raise ValueError("07: check DisplayNumber Run.Text binding")
    settings=ET.parse(app/"SettingWindow.xaml")
    if not any(e.attrib.get("Click")=="ExportRegistry_Click" for e in settings.iter()):
        raise ValueError("08: export entry absent")
    source=(app/"SettingWindow.xaml.cs").read_text(encoding="utf-8-sig")
    start=source.index("void ExportRegistry_Click(")
    method=source[start:source.index("\n        }",start)]
    block=re.search(r"^(?P<pad>[ \t]*)if\s*\(\s*!test\s*\)\s*\{(?P<body>.*?)\n(?P=pad)\}",method,re.S|re.M)
    if not (block and "IntegrationTestRuntime.IsEnabled" in method
            and "SaveFileDialog" in block["body"] and "ShowDialog(this)" in block["body"]
            and method.count("ShowDialog(")==1 and method.count("SaveFileDialog")==1
            and "test ? IntegrationTestRuntime.DataRoot : null" in method
            and "RegistryExport.SaveAsync" in method[block.end():]):
        raise ValueError("08: review modal dialog isolation and test output root")
    return ["07-binding-static","08-export-static"]
