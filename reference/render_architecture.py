from pathlib import Path
from PIL import Image,ImageDraw,ImageFont
R=Path(__file__).resolve().parents[1]
im=Image.new('RGB',(1600,1080),'#0D0B16');d=ImageDraw.Draw(im)
font=lambda n,b=False:ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans'+('-Bold.ttf' if b else '.ttf'),n)
fg='#F5F3FF';muted='#B5AFC4';accent='#A78BFA';line='#51416F'
def box(x,y,w,h,title,sub,color='#171326'):
 d.rounded_rectangle((x,y,x+w,y+h),15,fill=color,outline=line,width=2)
 d.text((x+20,y+17),title,font=font(22,True),fill=fg)
 for i,phrase in enumerate(sub):d.text((x+20,y+54+i*24),phrase,font=font(15),fill=muted)
def arr(x,y,x2,y2):
 d.line((x,y,x2,y2),fill=accent,width=3)
 if y2>y:d.polygon([(x2,y2),(x2-7,y2-12),(x2+7,y2-12)],fill=accent)
d.text((44,26),'IGNITE 5.1  /  ARQUITETURA DE SEGURANÇA E MANUTENÇÃO',font=font(30,True),fill=fg)
d.text((44,71),'Blueprint • não implementação homologada em Windows',font=font(18),fill=muted)
box(44,117,1512,107,'UI WPF  ·  agente na bandeja (sem elevação)','Visão geral, CPU, Desempenho, Gaming, Debloat, Aplicativos, Drivers, Sistema, Saúde do PC, Recuperação'.split('|'))
arr(800,224,800,260)
box(44,260,1512,117,'Orquestrador: catálogo tipado + capability + consentimento + lock global',['Prévia → autorização → execução → readback → histórico. R2 por ação; nunca no boot ou ciclo automático.','Bloqueio por conflito, policy, game/live, servicing, saúde física e infecção ativa.'])
for x in [229,615,1001,1387]:arr(x,377,x,419)
box(44,419,369,158,'Worker de scan isolado',['ClamAV oficial (sob demanda)','Sem Defender obrigatório','YARA-X opcional'])
box(430,419,369,158,'Adaptador Defender',['Provider opcional / WSC','Política residente intacta','Ações oficiais'])
box(816,419,369,158,'Broker mínimo',['IPC autenticado + ACL','Cofre R2 / DISM / SFC','Sem shell arbitrário'])
box(1202,419,354,158,'Providers Windows',['SSD / WUA / PnP','CHKDSK / limpeza nativa','Diagnóstico e leitura'])
for x in [229,615,1001,1387]:arr(x,577,x,619)
box(44,619,1512,116,'Journal e evidência',['SQLite + ID de operação + before/after + consentimento. Rail de falhas e reconciliação de reboot/crash.','Cofre: identidade + hash + cópia AES-GCM/DPAPI verificada + flush → remoção por handle seguro → readback.'])
arr(800,735,800,778)
box(44,778,733,170,'Atualizações separadas',['App: feed/manifesto assinado, versão e instalador.','Engine: release oficial, hash, RID, licença, SBOM.','DB: FreshClam, validade, readback e origem.'])
box(823,778,733,170,'Recuperação e auditoria',['Revisão de detecção → triagem / quarentena elegível.','Inventário de alterações → CAS autorizado → recheck.','Regressão AC01–152 + build + VM + hardware.'])
d.text((44,1000),'Gate público: sem evidência real de código, Windows, hardware e assinatura, liberação bloqueada.',font=font(21,True),fill='#F1C26D')
im.save(R/'docs/06_FLUXO_ARQUITETURA.png',optimize=True)
