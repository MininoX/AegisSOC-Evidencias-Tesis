#!/usr/bin/env python3
"""Reproduce los cálculos de la entrega archivada, sin red ni instalación."""
from pathlib import Path, PurePosixPath
import hashlib,tempfile,zipfile,subprocess,sys
root=Path(__file__).resolve().parent
for row in (root/'SHA256SUMS.txt').read_text().splitlines():
 expected,name=row.split('  ',1)
 if hashlib.sha256((root/name).read_bytes()).hexdigest()!=expected:raise ValueError('Hash distinto: '+name)
with tempfile.TemporaryDirectory(prefix='aegissoc-recalculo-') as tmp:
 with zipfile.ZipFile(root/'AegisSOC-Evidencias-Tesis.zip') as z:
  for info in z.infolist():
   parts=PurePosixPath(info.filename)
   if parts.is_absolute() or '..' in parts.parts:raise ValueError('Ruta de archivo inválida')
  z.extractall(tmp)
 subprocess.run([sys.executable,str(Path(tmp)/'scripts/recalcular.py')],check=True)

 # Validate selected source/DB/DOM records with the conserved original classifiers.
 with zipfile.ZipFile(root/'Capturas-Publicas-Verificables.zip') as z:
  for info in z.infolist():
   parts=PurePosixPath(info.filename)
   if parts.is_absolute() or '..' in parts.parts:raise ValueError('Ruta de captura inválida')
  z.extractall(Path(tmp)/'capturas')
 with zipfile.ZipFile(root/'Instrumentacion-Laboratorio.zip') as z:
  for info in z.infolist():
   parts=PurePosixPath(info.filename)
   if parts.is_absolute() or '..' in parts.parts:raise ValueError('Ruta de instrumento inválida')
  z.extractall(Path(tmp)/'instrumentacion')
 for script,family,extra in [('summarize-lab-browser-availability.py','disponibilidad',[]),('summarize-lab-browser-security.py','seguridad',['--series','security-visible-02']),('summarize-lab-segment-egress.py','salida',[])]:
  subprocess.run([sys.executable,str(Path(tmp)/'instrumentacion'/script),'--root',str(Path(tmp)/'capturas'/family),'--output',str(Path(tmp)/(family+'.json'))]+extra,check=True)
 print('Los tres verificadores finalizaron correctamente sobre las capturas públicas seleccionadas.')
