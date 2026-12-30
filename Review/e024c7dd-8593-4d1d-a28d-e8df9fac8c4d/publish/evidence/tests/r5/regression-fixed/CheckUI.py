from pathlib import Path
import xml.etree.ElementTree as ET,sys
d=Path(sys.argv[1])
x='{http://schemas.microsoft.com/winfx/2006/xaml}'
roots={p.name:ET.parse(p).getroot() for p in d.glob('*.xaml')}
r=roots['MainWindow.xaml']
parents={v:u for u in r.iter() for v in u}
names={n.get(x+'Name'):n for n in r.iter()}
for k in ('DeskModeButton','Options31V','ViewPicked31V','RegistrationButton'):
 n=names[k]
 assert 'Collapsed' in (n.get('Visibility'),parents[n].get('Visibility'))
assert names['Grip31V'].get('DragCompleted')=='CommitPaneWidth31X'
assert names['BoardScroll31U'].get('PanningMode')=='VerticalOnly'
assert any(n.get(x+'Name')=='PART_Track' for n in names['BoardScroll31U'].iter())
for f in ['MainWindow.xaml','ClassroomBar31G.xaml','DeskChrome31H.xaml']:
 assert len([n for n in roots[f].iter() if n.get('Source')=='{DynamicResource MultiQuestBrand31X}'])==1
 assert '#9889FF' not in (d/f).read_text()
mark=next(n for n in roots['App.xaml'].iter() if n.get(x+'Key')=='MultiQuestBrand31X')
tiles={n.get('Rect'):g.get('Brush') for g in mark.iter() if g.get('Brush') for n in g.iter() if n.get('Rect') and n.get('RadiusX')==n.get('RadiusY')=='19'}
assert tiles=={f'{i},{j},108,108':'#B7ACFF' if i and not j else '#9C89FF' for i in (0,132) for j in (0,132)}
assert 'm.Fold?UI.Dock.Top:UI.Dock.Right' in (d/'MainWindow.Desk31V.cs').read_text()
print('XML and structural checks PASS',len(roots),'XAML files, 3 brand surfaces, 4 tiles')
assert names['ContentSwitch436'].get('Visibility')=='Collapsed'
assert not any('DisplayNumber' in str(n.attrib) for n in r.iter() if n.tag.endswith('}Run'))
for f in ['MainWindow.xaml','DeviceWindow.xaml']:
 assert sum(n.get('ContentTemplate')=='{DynamicResource BatteryBadge31X}' for n in roots[f].iter())==1
assert sum(n.get('Text')=='{Binding BatteryBadge.Percent}' for n in roots['App.xaml'].iter())==1
print('Catalog, tile number, shared battery template PASS')
