from __future__ import annotations
import subprocess,sys,tempfile,unittest
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from measure_install_footprint import directory_bytes,measure
class InstallationFootprintTests(unittest.TestCase):
 def setUp(self):
  self.temporary=tempfile.TemporaryDirectory(); self.root=Path(self.temporary.name)
  subprocess.run(["git","init","--quiet"],cwd=self.root,check=True)
  (self.root/"README.md").write_bytes(b"tracked-source")
  (self.root/"Models").mkdir(); (self.root/"Models"/"weights.bin").write_bytes(b"model-data")
  subprocess.run(["git","add","README.md"],cwd=self.root,check=True)
 def tearDown(self): self.temporary.cleanup()
 def test_measure_separates_tracked_source_git_and_runtime_data(self):
  result=measure(self.root)
  self.assertEqual(1,result["tracked_files"]); self.assertEqual(len(b"tracked-source"),result["tracked_bytes"])
  self.assertGreater(result["git_bytes"],0); self.assertEqual(len(b"model-data"),result["runtime"]["Models"])
  self.assertEqual(result["tracked_bytes"]+result["git_bytes"],result["checkout_total_bytes"])
 def test_directory_size_does_not_follow_symlinks(self):
  external=self.root/"external"; external.mkdir(); (external/"large.bin").write_bytes(b"x"*1024)
  link=self.root/"linked-runtime"; link.symlink_to(external,target_is_directory=True)
  self.assertEqual(0,directory_bytes(link))
if __name__=="__main__": unittest.main()
