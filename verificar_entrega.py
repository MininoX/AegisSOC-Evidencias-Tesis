#!/usr/bin/env python3
"""Integridad del repositorio, archivos de fuentes y paquetes originales."""
from pathlib import Path,PurePosixPath
import hashlib,json,tarfile
R=Path(__file__).resolve().parent
for row in (R/'SHA256SUMS.txt').read_text().splitlines():
 expected,name=row.split('  ',1)
 if hashlib.sha256((R/name).read_bytes()).hexdigest()!=expected:raise ValueError('SHA-256 distinto: '+name)
versions=json.loads((R/'VERSIONES.json').read_text())
for v in versions['cortes']:
 for field,hashfield in [('fuentes','fuentes_sha256'),('paquete_original','paquete_original_sha256')]:
  p=R/v[field]
  if hashlib.sha256(p.read_bytes()).hexdigest()!=v[hashfield]:raise ValueError('Paquete diferente: '+p.name)
  with tarfile.open(p) as t:
   for m in t.getmembers():
    n=PurePosixPath(m.name)
    if n.is_absolute() or '..' in n.parts or m.issym() or m.islnk():raise ValueError('Ruta no admisible: '+m.name)
   if field=='fuentes':
    prefix='AegisSOC-v'+v['version']+'/'
    for needed in ['scripts/001_init.sql','scripts/common.sh','scripts/00-preparar-centos.sh','scripts/10-postgresql.sh','scripts/25-certificado-tls.sh','scripts/40-wazuh.sh','scripts/50-ollama.sh','scripts/60-checkmk.sh','scripts/70-suricata-rsyslog.sh','AegisSOC_App/api/AegisSoc.Api.csproj','AegisSOC_App/api/packages.lock.json','AegisSOC_App/frontend/package-lock.json','AegisSOC_App/install-api.sh','AegisSOC_App/install-frontend.sh','AegisSOC_App/create-admin.sh','AegisSOC_App/configure-connectors.sh','AegisSOC_App/database/016_ai_job_cancellation.sql','AegisSOC_App/tests/integration.py']:
     t.getmember(prefix+needed)
   else:
    root=next(m.name for m in t.getmembers() if m.name.endswith('/COMMIT')).rsplit('/',1)[0]+'/'
    if t.extractfile(root+'COMMIT').read().decode().strip()!=v['commit_aplicacion']:raise ValueError('Commit de publicación distinto')
    for row in t.extractfile(root+'SHA256SUMS').read().decode().splitlines():
     expected,name=row.split(None,1)
     if hashlib.sha256(t.extractfile(root+name.removeprefix('./')).read()).hexdigest()!=expected:raise ValueError('Contenido binario distinto')
 print('Correcto:',v['version'],'fuentes, instaladores, migraciones y paquete original')
published=json.loads((R/'CODIGO_PUBLICADO.json').read_text())
with tarfile.open(R/'AegisSOC-v1.16.9-fuentes.tar.gz') as t:
 for entry in published['archivos']:
  name=entry['ruta']
  content=(R/name).read_bytes()
  if hashlib.sha256(content).hexdigest()!=entry['sha256']:raise ValueError('Copia navegable distinta: '+name)
  original='AegisSOC-v1.16.9/'+name.removeprefix('codigo/1.16.9/')
  if t.extractfile(original).read()!=content:raise ValueError('Copia distinta al commit: '+name)
print('Correcto:',len(published['archivos']),'archivos navegables idénticos al corte 1.16.9')
print('Integridad de la entrega: correcta')
