from pathlib import Path
import sys,subprocess,tempfile,json
m=Path(sys.argv[1]).resolve()
sdk=Path(sys.argv[2]).resolve()
def part(file,x,y):
 s=(m/file).read_text(encoding='utf-8-sig')
 i=s.index(x);return s[i:s.index(y,i)]
c='MainWindow.Classroom.cs'
d='ConnectionDiagnostics.cs'
main='MainWindow.AutoDisplay31P.cs'
src=Path(__file__).with_name('Fixture.cs').read_text(encoding='utf-8')
src=src.replace('//TARGETS',part(c,'public sealed class ClassroomTarget','public partial class MainWindow')).replace('//PICK',part(c,'    private bool SelectionValid()', '\n    }\n')+'\n    }\n'+part(c,'    private void PickDevice(', '    private void ResetTargets(')).replace('//WALL',part(c,'        bool valid=SelectionValid();','        int count=_displayedScope.Length;')).replace('//ELIGIBLE',part(main,'    private bool Eligible31P','    private readonly Dictionary<Device,string> _reason31S')).replace('//MANUAL',part(d,'    public static bool IsManualStop','    private static bool IsCaptureUnhealthy')+part(d,'    private static bool TryGetJsonBoolean','    private static bool TryGetJsonInt64'))
cs="MainWindow.xaml.cs"
spec=Path(__file__).with_name("DeskTests.cs").read_text(encoding="utf-8")
spec=spec.replace("//AGREES",part(c,"    private bool SelectionAgrees","    private void RejectSelection")).replace("//VIEWERS",part(cs,'private readonly Dictionary<Device,DeviceWindow>', 'private void OpenDeviceBtn_Click').replace("System.Windows.WindowStartupLocation.Manual","1")).replace("//SCOPE",part("MainWindow.Bulk.cs","    private bool ScopeUnchanged","    private string[] ExcludedRows")).replace("//GRID",part("ClassroomWall.cs","    private static int Columns","    private Size Layout"))
spec+=part("ClassroomDialog.xaml.cs","internal enum LessonGroup","public partial class ClassroomDialog")
spec=spec.replace("//CLICK",part("MainWindow.Board31U.cs","    private async Task PickBoard31U","\n}")).replace("//CLEAR",part("MainWindow.Board31U.cs","    private void ClearBoard31U","    private void SyncBoard31U"))
src='global using System.Diagnostics;\n'+src.replace('static async Task Main(){','static async Task Main(){await Exercise();')+spec
with tempfile.TemporaryDirectory() as t:
 f=Path(t)/'test.cs';f.write_text(src,encoding='utf-8')
 dot=sdk/('dotnet.exe' if sys.platform=='win32' else 'dotnet')
 csc=next(sdk.glob('sdk/8.*/Roslyn/bincore/csc.dll'))
 refs=list(next(sdk.glob('packs/Microsoft.NETCore.App.Ref/8.*/ref/net8.0')).glob('*.dll'))
 out=Path(t)/'test.dll'
 files=['Thermal31Y','ClassroomPower','DeskProfile31V','BoardSelection31U','Recovery31U','MainWindow.Startup31U','Hf31T','AutoMirrorGate','AgentHealthObservationPolicy','CaptureIntentContract']
 subprocess.run([str(dot),str(csc),'-nologo','-nullable:enable','-out:'+str(out),*['-r:'+str(r) for r in refs],str(f),*[str(m/(name+'.cs')) for name in files]],check=True)
 out.with_suffix('.runtimeconfig.json').write_text(json.dumps(dict(runtimeOptions=dict(tfm='net8.0',framework=dict(name='Microsoft.NETCore.App',version='8.0.0')))))
 subprocess.run([str(dot),str(out)],cwd=t,check=True)
