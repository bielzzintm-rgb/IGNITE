from pathlib import Path
from PIL import Image,ImageDraw,ImageFont
import json
R=Path(__file__).resolve().parents[1];A=R/'assets_60';A.mkdir(exist_ok=True)
F='/usr/share/fonts/truetype/dejavu/DejaVuSans'
font=lambda n,b=False:ImageFont.truetype(F+('-Bold.ttf' if b else '.ttf'),n)
P={'bg':'#100D18','side':'#15111E','card':'#1B1628','elev':'#241D33','border':'#382D4C','primary':'#7947DD','accent':'#B59AFD','fg':'#F6F3FF','muted':'#C0B9D0','green':'#78D9A5','warn':'#EEC57D','red':'#F28A8A'}
def box(x,y,w,h,fill=None,border=None,r=9):d.rounded_rectangle((x,y,x+w,y+h),r,fill or P['card'],border or P['border'],1)
def t(x,y,s,n=14,c='fg',b=False):d.text((x,y),s,font=font(n,b),fill=P.get(c,c))
def rule(x,y,x2,y2,c='border',w=1):d.line((x,y,x2,y2),fill=P.get(c,c),width=w)
def btn(x,y,w,label,main=False,disabled=False,h=37):
 box(x,y,w,h,P['primary'] if main and not disabled else P['elev'],P['primary'] if main and not disabled else P['border'],7)
 tw=d.textlength(label,font=font(13,True));t(x+(w-tw)/2,y+(h-16)/2,label,13,'muted' if disabled else 'fg',True)
def wrap(x,y,s,w,n=14,c='muted',b=False,spacing=5):
 lines=[];line=''
 for word in s.split():
  nxt=(line+' '+word).strip()
  if d.textlength(nxt,font=font(n,b))>w and line:lines.append(line);line=word
  else:line=nxt
 if line:lines.append(line)
 for i,l in enumerate(lines):t(x,y+i*(n+spacing),l,n,c,b)
 return y+len(lines)*(n+spacing)
def checkbox(x,y,state):
 col=P['accent'] if state=='checked' else P['border'];box(x,y,20,20,P['primary'] if state=='checked' else P['card'],col,4)
 if state=='checked':d.line((x+4,y+10,x+8,y+15,x+16,y+5),fill=P['fg'],width=2)
 if state=='locked':rule(x+5,y+10,x+15,y+10,'muted',2)
def icon(x,y,k,selected=False):
 c=P['accent'] if selected else P['muted']; d.rounded_rectangle((x,y,x+22,y+22),5,outline=c,width=1)
 if k=='cpu':
  d.rectangle((x+6,y+6,x+16,y+16),outline=c,width=1)
  for i in (7,15):rule(x+i,y+3,x+i,y+6,c);rule(x+i,y+16,x+i,y+19,c)
 elif k=='driver':
  d.rectangle((x+4,y+13,x+18,y+18),outline=c,width=1);d.line((x+11,y+3,x+11,y+11,x+7,y+7),fill=c,width=2);rule(x+11,y+11,x+15,y+7,c,2)
 elif k=='game':
  d.rounded_rectangle((x+3,y+6,x+19,y+16),4,outline=c,width=1);rule(x+5,y+11,x+10,y+11,c);rule(x+7,y+8,x+7,y+14,c);d.ellipse((x+14,y+9,x+16,y+11),fill=c)
 elif k=='list':
  for i in (5,11,17):rule(x+8,y+i,x+18,y+i,c);d.rectangle((x+3,y+i-1,x+5,y+i+1),fill=c)
 elif k=='home':
  d.line((x+3,y+10,x+11,y+3,x+19,y+10,x+19,y+18,x+13,y+18,x+13,y+12,x+9,y+12,x+9,y+18,x+3,y+18,x+3,y+10),fill=c,width=1)
 elif k=='activity':
  d.line((x+3,y+12,x+7,y+12,x+9,y+5,x+13,y+17,x+15,y+10,x+19,y+10),fill=c,width=2)
 elif k=='network':
  for xx,yy in [(x+8,y+3),(x+3,y+14),(x+14,y+14)]:d.rectangle((xx,yy,xx+5,yy+5),outline=c,width=1)
  d.line((x+11,y+8,x+11,y+11,x+5,y+11,x+5,y+14),fill=c,width=1);d.line((x+11,y+11,x+16,y+11,x+16,y+14),fill=c,width=1)
 elif k=='apps':
  for xx in [x+4,x+12]:
   for yy in [y+4,y+12]:d.rectangle((xx,yy,xx+5,yy+5),outline=c,width=1)
 elif k=='health':
  d.polygon([(x+11,y+3),(x+18,y+6),(x+18,y+13),(x+11,y+19),(x+4,y+13),(x+4,y+6)],outline=c,width=1);d.line((x+7,y+10,x+10,y+13,x+15,y+8),fill=c,width=1)
 elif k=='history':
  d.arc((x+4,y+4,x+18,y+18),30,340,fill=c,width=2);d.line((x+11,y+7,x+11,y+12,x+15,y+14),fill=c,width=1)
 else:
  for i,xx in [(6,8),(11,14),(16,10)]:
   rule(x+4,y+i,x+18,y+i,c);d.ellipse((x+xx-2,y+i-2,x+xx+2,y+i+2),fill=P['side'],outline=c)
NAV=[('Início','home'),('CPU','cpu'),('Desempenho','activity'),('Gaming','game'),('Rede','network'),('Debloat','list'),('Aplicativos','apps'),('Drivers','driver'),('Sistema','system'),('Saúde do PC','health'),('Recuperação','history')]
def shell(page,title,sub,W=1440,H=900):
 global im,d,CW,X,Y
 im=Image.new('RGB',(W,H),P['bg']);d=ImageDraw.Draw(im)
 compact=W<1200;sw=68 if compact else 216;X=sw+22;CW=W-X-22
 d.rectangle((0,0,sw,H),fill=P['side']);rule(sw,0,sw,H)
 d.ellipse((18,16,43,36),outline=P['accent'],width=2);d.polygon([(27,36),(35,15),(47,11),(42,26)],fill=P['accent'])
 if not compact:t(57,15,'IGNITE',23,'fg',True)
 y=70
 for i,(label,k) in enumerate(NAV):
  if label==page:box(9,y,sw-18,36,P['elev'],P['accent'],7)
  icon(23,y+7,k,label==page)
  if not compact:t(58,y+10,label,14,'fg' if label==page else 'muted',label==page)
  y+=39 if compact else 45
 icon(23,H-67,'system')
 if not compact:t(58,H-63,'Configurações',14,'muted')
 t(X,15,page,15,'fg',True);t(X,35,'6.0  •  PRÉVIA',10,'accent',True)
 if compact:
  btn(W-146,13,118,'Detalhes')
 else:
  for i,(k,val) in enumerate([('CPU','17%'),('GPU','26%'),('RAM','46%'),('DISCO ATIVO','4%'),('PROC','209')]):
   xx=X+285+i*117;box(xx,12,110,42);t(xx+8,17,k,10,'muted');t(xx+8,31,val,14,'fg',True)
  t(W-125,24,'—    □    ×',16,'muted')
 rule(sw,62,W,62)
 t(X,80,title,26,'fg',True);wrap(X,115,sub,CW-10,13)
 Y=151
def tabs(labels,selected):
 x=X
 for lab in labels:
  w=int(d.textlength(lab,font=font(13,True)))+24;box(x,Y,w,33,P['elev'] if selected==lab else P['card'],P['accent'] if selected==lab else P['border'],7);t(x+12,Y+8,lab,13,'fg' if lab==selected else 'muted',True);x+=w+7
def heading(y,s):t(X,y,s,18,'fg',True)
def foot(label='Protótipo • valores ilustrativos • nenhuma alteração executada'):
 rule(X,im.height-30,im.width-22,im.height-30);t(X,im.height-23,label,10,'muted')
def save(n):im.save(A/(n+'.png'),optimize=True)
shell('Debloat','Serviços do Windows','Escolha o que deseja modificar. Serviços essenciais ficam protegidos.')
tabs(['Aplicativos','Serviços','Recursos','Inicialização','Tarefas','Privacidade'],'Serviços')
box(X,199,CW,88)
t(X+16,211,'Recomendado — serviços opcionais',18,'fg',True)
t(X+16,241,'A seleção só inclui serviços verificados e permite desmarcar cada item.',13,'muted')
btn(X+CW-403,224,180,'Analisar serviços');btn(X+CW-208,224,192,'Revisar seleção',True)
for i,(lab,val) in enumerate([('Todos os serviços','126*'),('Selecionáveis','2*'),('Já ajustados','5*'),('Protegidos','36*')]):
 xx=X+i*(CW//4);box(xx,302,CW//4-9,74);t(xx+14,315,lab,13,'muted');t(xx+14,337,val,24,'fg',True)
box(X,389,CW,49);t(X+14,406,'Buscar serviços…',14,'muted');btn(X+CW-406,395,190,'Selecionar elegíveis');btn(X+CW-205,395,189,'Limpar seleção')
box(X,451,CW,337)
t(X+16,464,'Seleção / serviço',13,'muted',True);t(X+384,464,'Estado atual',13,'muted',True);t(X+565,464,'Proposta',13,'muted',True);t(X+773,464,'Status',13,'muted',True)
rows=[('checked','Demonstração de loja','Automático','Desativar','Exemplo selecionável','Loja não usada — verificar compatibilidade.'),('open','Fax','Manual','Desativar','Exemplo selecionável','Fax não utilizado — escolha manual.'),('locked','Mapas offline','Desativado','Manter','Já ajustado','Nenhuma mudança necessária.'),('locked','Windows Update','Manual','Manter','Protegido','Atualizações e segurança.'),('locked','Registro remoto','Não verificado','Manter','Em análise','Verificar administração remota.')]
for i,(state,label,cur,prop,status,desc) in enumerate(rows):
 y=490+i*57
 if i%2==0:box(X+8,y-3,CW-16,53,P['elev'],P['elev'],5)
 checkbox(X+18,y+11,state);t(X+47,y+5,label,15,'fg',True);t(X+47,y+25,desc,11,'muted');t(X+384,y+13,cur,13);t(X+565,y+13,prop,13);t(X+773,y+13,status,13,'green' if state=='checked' else 'muted')
t(X+16,803,'1 item selecionado • exemplo de interface',15,'accent',True);btn(X+CW-406,797,190,'Restaurar alterações');btn(X+CW-205,797,189,'Revisar e aplicar',True)
foot('Protótipo • *contagens fictícias; o app deve mostrar inventário medido e homologação real.')
save('01_debloat_amplo')
# compact 900 x 700; within content, scroll lower items, footer fixed separate
shell('Debloat','Serviços do Windows','Selecione somente os serviços elegíveis.',900,700)
tabs(['Serviços','Aplicativos','Mais opções'],'Serviços')
box(X,196,CW,88);t(X+13,206,'Recomendado',17,'fg',True);t(X+13,230,'1 selecionado • exemplo',13,'muted')
btn(X+CW-270,213,120,'Analisar');btn(X+CW-140,213,126,'Revisar',True)
box(X,296,CW,40);t(X+13,307,'Buscar…',13,'muted');btn(X+CW-284,299,134,'Marcar elegíveis',h=32);btn(X+CW-140,299,126,'Limpar',h=32)
for i,(state,label,cur,prop,status,desc) in enumerate(rows[:3]):
 y=348+i*87;box(X,y,CW-10,79);checkbox(X+13,y+11,state);t(X+43,y+8,label,15,'fg',True);t(X+43,y+33,cur+'  →  '+prop,13,'muted');t(X+43,y+53,desc,12,'muted');t(X+CW-180,y+11,status,12,'accent' if state=='checked' else 'muted')
box(X+CW-6,348,4,249,P['border'],P['border'],2);box(X+CW-6,348,4,87,P['accent'],P['accent'],2)
rule(X,620,im.width-22,620);btn(X,629,187,'Restaurar alterações');btn(X+CW-189,629,189,'Revisar e aplicar',True);t(X+205,641,'1 selecionado',13,'accent',True)
foot('900 × 700 • modo compacto ilustrativo • conteúdo rolável')
save('02_debloat_compacto')
shell('CPU','Boost e desempenho','Entenda a velocidade do processador sem precisar instalar outro aplicativo.')
tabs(['Visão geral','Estacionamento','Energia','Boost e desempenho'],'Boost e desempenho')
for i,(lab,val,desc) in enumerate([('Frequência base','3,60 GHz','Especificação AMD'),('Boost de fábrica','até 4,20 GHz','Limite anunciado, não garantido'),('Frequência agora','N/D','Aguardando medição confiável')]):
 ww=CW//3-8;x=X+i*(CW//3);box(x,204,ww,112);t(x+17,216,lab,14,'muted',True);t(x+17,243,val,28,'fg',True);t(x+17,283,desc,12,'muted')
box(X,331,CW,247);t(X+16,344,'Comparar planos de energia',19,'fg',True)
for i,(lab,a,b) in enumerate([('Plano ativo','A verificar',''),('Modo turbo','A verificar',''),('Limite de frequência','A verificar',''),('Preferência de energia','A verificar','')]):
 y=385+i*41;rule(X+14,y-3,X+CW-14,y-3);t(X+17,y+8,lab,14,'fg');t(X+360,y+8,a,14,'muted');t(X+710,y+8,'Referência Quick CPU: não capturada',13,'muted')
box(X,593,CW,186);t(X+16,608,'Boost de fábrica',20,'fg',True);wrap(X+16,642,'Prioriza o turbo suportado pelo processador dentro dos limites de temperatura, energia e fabricante.',CW-230,15);t(X+16,688,'Não altera voltagem, multiplicador ou BIOS. Não garante 4,2 GHz.',14,'muted')
btn(X+CW-407,724,190,'Comparar plano');btn(X+CW-204,724,188,'Revisar ajuste',True)
foot();save('03_cpu_boost')
shell('Drivers','Central de drivers','Verifique pacotes em fontes oficiais, sem depender do Windows Update.')
tabs(['Visão geral','Catálogo independente','Ausentes','Atualizações','Histórico'],'Catálogo independente')
box(X,202,CW,148);t(X+18,218,'Catálogo independente IGNITE',21,'fg',True);t(X+18,254,'Servidor ainda não configurado',16,'warn',True);wrap(X+18,281,'O inventário local continua disponível. Não consultaremos o Windows Update automaticamente.',CW-240,14)
btn(X+CW-216,290,200,'Verificar catálogo',False,True)
box(X,366,CW,189);t(X+18,382,'Dispositivos encontrados',18,'fg',True);t(X+18,418,'Informações do hardware',14,'muted');t(X+455,418,'Disponibilidade de atualização',14,'muted')
for i,(a,b) in enumerate([('Adaptador de vídeo','Não consultada'),('Adaptador de rede','Não consultada'),('Controlador de áudio','Não consultada')]):
 y=447+i*30;t(X+18,y,a,14);t(X+455,y,b,14,'muted')
box(X,570,CW//2-8,194);t(X+16,586,'Importar pacote oficial',19,'fg',True);wrap(X+16,624,'Valide um pacote de driver baixado do fabricante e revise antes de instalar.',CW//2-55,14);btn(X+16,711,207,'Importar pacote')
x=X+CW//2+8;box(x,570,CW//2-8,194);t(x+16,586,'Mais opções',19,'fg',True);wrap(x+16,624,'Consulta pelo Windows Update somente quando solicitada por você.',CW//2-55,14);btn(x+16,711,237,'Consulta opcional')
foot();save('04_drivers_independentes')
shell('Sistema','Armazenamento e memória','Ferramentas extras com explicações e escolha individual.')
tabs(['Privacidade','Armazenamento','Diagnóstico'],'Armazenamento')
box(X,202,CW,205);t(X+18,219,'Hibernação',22,'fg',True);t(X+18,258,'Status: a verificar',15,'muted');wrap(X+18,292,'Desativar pode liberar espaço, mas remove a hibernação e a inicialização rápida. Não é um ajuste de FPS.',CW-270,15)
btn(X+CW-225,348,209,'Revisar opção')
box(X,423,CW,233);t(X+18,441,'Agrupamento de serviços',22,'fg',True);t(X+18,479,'Diagnóstico — somente leitura',16,'accent',True);wrap(X+18,511,'O Windows separa serviços para melhorar isolamento e confiabilidade. Reduzir o número de processos não garante melhoria de desempenho.',CW-60,15);btn(X+18,595,208,'Analisar agrupamento')
box(X,672,CW,93);t(X+18,689,'Sua segurança vem primeiro',17,'fg',True);t(X+18,720,'Alterações experimentais de registro não são executadas pelo aplicativo de produção.',14,'muted')
foot();save('05_sistema')
shell('Debloat','Revisar e aplicar','Confirme somente alterações compreendidas e compatíveis.')
box(X,166,CW,103);t(X+17,182,'1 item selecionado • exemplo de prévia',21,'fg',True);t(X+17,218,'Nenhuma mudança foi feita ainda.',15,'muted')
box(X,286,CW,239);t(X+18,303,'Demonstração de loja',20,'fg',True);t(X+18,339,'Estado atual: Automático  →  Proposta: Desativar',16,'accent',True);wrap(X+18,375,'O modo de demonstração usado em lojas deixará de iniciar. Aplicar somente após verificar se este recurso não é usado.',CW-45,15);t(X+18,441,'Atenção: mudança importante. Será criada uma cópia da configuração anterior.',14,'warn')
btn(X+CW-202,474,186,'Detalhes técnicos')
box(X,542,CW,153);t(X+18,556,'Antes de continuar',18,'fg',True);checkbox(X+18,590,'open');t(X+49,589,'Entendi o efeito e quero aplicar somente este item.',15);t(X+48,622,'A configuração anterior poderá ser restaurada se ainda for compatível.',13,'muted')
btn(X,722,180,'Voltar à seleção');btn(X+CW-190,722,190,'Aplicar',False,True)
foot();save('06_revisao_linguagem')
shell('Início','Otimização em andamento','Acompanhe o que está sendo feito no seu computador.')
box(X,177,CW,515);t(X+22,194,'Preparando as ações selecionadas',23,'fg',True);t(X+22,238,'Verificando ajustes • exemplo',16,'muted');t(X+22,279,'50%',34,'accent',True);t(X+CW-220,291,'4 de 8 verificados',15,'muted');box(X+22,331,CW-44,11,P['elev']);box(X+22,331,(CW-44)//2,11,P['primary'],P['primary'],5)
for i,(label,status) in enumerate([('Análise de compatibilidade','Concluída'),('Cópia das configurações','Concluída'),('Aplicação do plano selecionado','Em execução'),('Confirmação das alterações','Aguardando')]):
 y=369+i*54;t(X+24,y,label,17);t(X+CW-185,y,status,15,'green' if status=='Concluída' else 'muted')
btn(X+CW-209,630,187,'Solicitar cancelamento')
foot('Progresso ilustrativo; aplicativo deverá usar apenas dados mensuráveis reais.');save('07_progresso')
files=sorted(A.glob('0[1-7]*.png'));atlas=Image.new('RGB',(1440,1870),P['bg']);dd=ImageDraw.Draw(atlas);dd.text((22,15),'IGNITE 6.0 — NOVAS TELAS / PRÉVIA',font=font(25,True),fill=P['fg'])
for i,p in enumerate(files):
 img=Image.open(p);img.thumbnail((700,438));atlas.paste(img,(15+(i%2)*715,55+(i//2)*451))
atlas.save(A/'00_atlas.png',optimize=True)
print('7 telas + atlas')
