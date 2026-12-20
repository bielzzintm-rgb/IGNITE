from PIL import Image,ImageDraw,ImageFont
from pathlib import Path
import math,random,json
R=Path(__file__).resolve().parents[1]; A=R/'assets'; A.mkdir(exist_ok=True)
W,H=1440,900
F='/usr/share/fonts/truetype/dejavu/DejaVuSans'; font=lambda n,b=False:ImageFont.truetype(F+('-Bold.ttf' if b else '.ttf'),n)
P={'bg':'#0D0B16','side':'#100D1C','card':'#171326','elev':'#201A31','border':'#342A49','primary':'#7443DC','accent':'#A78BFA','fg':'#F5F3FF','muted':'#B5AFC4','green':'#71D6A2','warn':'#F1C26D','red':'#F28A8A'}
def rr(x,y,w,h,fill=None,border=None,r=10):d.rounded_rectangle((x,y,x+w,y+h),r,fill or P['card'],border or P['border'],1)
def t(x,y,s,n=16,c=None,b=False):d.text((x,y),s,font=font(n,b),fill=c or P['fg'],anchor='lt')
def line(x1,y1,x2,y2,color=None,width=1):d.line((x1,y1,x2,y2),fill=color or P['border'],width=width)
def logo(x,y,s=1):
 d.ellipse((x,y+5*s,x+37*s,y+30*s),outline=P['accent'],width=max(1,int(2*s)))
 d.polygon([(x+17*s,y+28*s),(x+23*s,y+7*s),(x+42*s,y),(x+34*s,y+21*s)],fill=P['accent'])
def icon(x,y,k,active=False):
 c=P['accent'] if active else P['muted']; w=2
 if k=='game':
  d.rounded_rectangle((x,y+4,x+24,y+21),6,outline=c,width=2);line(x+4,y+12,x+11,y+12,c,2);line(x+7,y+8,x+7,y+16,c,2);d.ellipse((x+16,y+9,x+19,y+12),fill=c);d.ellipse((x+19,y+14,x+22,y+17),fill=c)
 elif k=='cpu':
  d.rounded_rectangle((x+4,y+4,x+21,y+21),3,outline=c,width=2);d.rectangle((x+8,y+8,x+17,y+17),outline=c,width=1)
  for i in [7,12,17]:line(x+i,y,x+i,y+4,c,2);line(x+i,y+21,x+i,y+25,c,2)
 elif k=='home':
  d.line((x+2,y+11,x+12,y+2,x+22,y+11,x+22,y+22,x+3,y+22,x+3,y+11),fill=c,width=w)
 elif k=='gauge':
  d.arc((x+2,y+3,x+24,y+25),180,360,fill=c,width=2);line(x+13,y+14,x+19,y+7,c,2);line(x+2,y+17,x+24,y+17,c,2)
 elif k=='list':
  for j in range(3): d.rectangle((x+2,y+3+7*j,x+6,y+7+7*j),outline=c);line(x+10,y+5+7*j,x+23,y+5+7*j,c,2)
 elif k=='grid':
  for a in [0,13]:
   for b in [0,13]:d.rounded_rectangle((x+a,y+b,x+a+10,y+b+10),2,outline=c,width=2)
 elif k=='plug':
  d.rounded_rectangle((x+5,y+7,x+20,y+17),3,outline=c,width=2);line(x+9,y+2,x+9,y+7,c,2);line(x+16,y+2,x+16,y+7,c,2);line(x+12,y+17,x+12,y+24,c,2)
 elif k=='history':
  d.arc((x+3,y+3,x+22,y+22),30,325,fill=c,width=2);d.polygon([(x+2,y+4),(x+10,y+4),(x+4,y+12)],fill=c);line(x+12,y+7,x+12,y+13,c,2);line(x+12,y+13,x+17,y+15,c,2)
 else:
  for i,xx in enumerate([7,16,10]):line(x+1,y+5+i*7,x+23,y+5+i*7,c,2);d.ellipse((x+xx-3,y+2+i*7,x+xx+3,y+8+i*7),fill=P['side'],outline=c,width=2)
def btn(x,y,w,label,kind='sec'):
 col=P['primary'] if kind=='main' else P['elev']; rr(x,y,w,39,col,P['primary'] if kind=='main' else P['border'],8); sw=d.textlength(label,font=font(14,True)); t(x+(w-sw)/2,y+11,label,14,P['fg'] if kind!='off' else P['muted'],True)
def tag(x,y,label,c='green'):
 ww=int(d.textlength(label,font=font(13,True)))+22; rr(x,y,ww,29,P['elev'],P['border'],7);t(x+11,y+7,label,13,P[c],True);return ww
def card(x,y,w,h,title,val,desc,percent=None):
 rr(x,y,w,h);t(x+18,y+17,title,15,P['muted'],True);t(x+18,y+47,val,33,None,True);t(x+18,y+h-27,desc,13,P['muted']);
 if percent is not None:rr(x+18,y+h-44,w-36,5,P['elev'],P['elev'],3);rr(x+18,y+h-44,max(4,int((w-36)*percent/100)),5,P['accent'],P['accent'],3)
def shell(area,title,sub,tabs=None):
 global im,d
 im=Image.new('RGB',(W,H),P['bg']);d=ImageDraw.Draw(im)
 d.rectangle((0,0,232,H),fill=P['side']);line(231,0,231,H)
 logo(20,22);t(66,28,'IGNITE',25,None,True)
 d.rectangle((233,0,W,79),fill=P['side']);line(232,79,W,79)
 t(255,18,area,17,None,True);t(255,45,'4.0  /  PROTÓTIPO',12,P['muted'],True)
 chips=[('CPU','28%'),('GPU','61%'),('RAM','46%'),('DISCO','3%'),('PROC','142')]
 for i,(a,b) in enumerate(chips):
  x=565+i*135;rr(x,18,126,43,P['card'],P['border'],8);t(x+10,24,a,11,P['muted'],True);t(x+10,40,b,15,None,True)
 t(1264,30,'—     □     ×',18,P['muted'])
 y=109
 for group,items in [('VISÃO GERAL',[('Início','home')]),('PERFORMANCE',[('CPU','cpu'),('Desempenho','gauge'),('Gaming','game')]),('MANUTENÇÃO',[('Debloat','list'),('Aplicativos','grid'),('Drivers','plug'),('Sistema','sliders'),('Recuperação','history')])]:
  t(21,y,group,11,P['muted'],True);y+=22
  for label,k in items:
   active=area==label
   if active:rr(12,y,208,41,P['elev'],P['accent'],8)
   icon(23,y+8,k,active);t(59,y+11,label,15,P['fg'] if active else P['muted'],active);y+=44
  y+=24
 if area=='Configurações':rr(12,763,208,41,P['elev'],P['accent'])
 icon(23,770,'sliders',area=='Configurações');t(59,772,'Configurações',15,P['fg'] if area=='Configurações' else P['muted'])
 line(15,830,217,830);t(22,847,'●  Agente: exemplo',12,P['green']);t(22,873,'IGNITE 4.0',11,P['muted'])
 t(257,103,title,31,None,True);t(257,145,sub,15,P['muted']);t(1200,110,'DADOS ILUSTRATIVOS',12,P['accent'],True)
 if tabs:
  selected=tabs[0]
  fixed={'CPU':['Visão geral','Estacionamento','Energia','Tuning'],'Desempenho':['Monitoramento','GPU','Memória','Processos','Diagnóstico avançado'],'Gaming':['Perfis','FPS/HUD','Carga simultânea','Latência','Benchmark'],'Drivers':['Visão geral','Ausentes','Atualizações','Problemas','Histórico'],'Configurações':['Aparência','Segundo plano','Atualizações']}
  tabs=fixed.get(area,tabs);x=258
  for i,lab in enumerate(tabs):
   ww=int(d.textlength(lab,font=font(14,True)))+31;rr(x,181,ww,39,P['elev'] if lab==selected else P['card'],P['accent'] if lab==selected else P['border'],7);t(x+15,192,lab,14,P['fg'] if lab==selected else P['muted'],True);x+=ww+8
 line(255,858,1417,858);t(258,875,'Prévia visual  •  operações dependem de compatibilidade e evidência',12,P['muted'])
def table(x,y,w,h,title,headers,rows,widths=None,action=None):
 rr(x,y,w,h);t(x+17,y+15,title,19,None,True);line(x+14,y+49,x+w-14,y+49)
 widths=widths or [w//len(headers)]*len(headers);pos=[x+17]
 for p in widths[:-1]:pos.append(pos[-1]+p)
 for xx,label in zip(pos,headers):t(xx,y+64,label,13,P['muted'],True)
 line(x+14,y+88,x+w-14,y+88)
 rh=min(49,max(31,(h-100-(50 if action else 0))//max(len(rows),1)))
 for i,row in enumerate(rows):
  yy=y+97+i*rh
  if i%2==0:rr(x+9,yy-5,w-18,rh-1,P['elev'],P['elev'],5)
  for j,(xx,s) in enumerate(zip(pos,row)):t(xx,yy+6,str(s),13,P['fg'] if j==0 else P['muted'],j==0)
 if action:btn(x+w-192,y+h-49,176,action,'main')
def graph(x,y,w,h,title,seed=7):
 rr(x,y,w,h);t(x+17,y+15,title,19,None,True)
 random.seed(seed);last=0.48;pts=[] 
 for i in range(65):
  last=min(.87,max(.18,last+random.uniform(-.20,.20)));pts.append((x+28+i*(w-56)/64,y+62+(1-last)*(h-95)))
 for k in range(4):line(x+25,y+65+k*(h-100)/3,x+w-24,y+65+k*(h-100)/3)
 d.line(pts,fill=P['accent'],width=3);t(x+20,y+h-23,'−60 s',12,P['muted']);t(x+w-70,y+h-23,'agora',12,P['muted'])
def panel(x,y,w,h,title,lines,action=None):
 rr(x,y,w,h);t(x+18,y+16,title,19,None,True)
 for i,(a,b) in enumerate(lines):
  yy=y+56+i*47;t(x+18,yy,a,13,P['muted']);t(x+18,yy+16,b,15,None,True)
 if action:btn(x+18,y+h-52,w-36,action,'main')
def save(name):im.save(A/(name+'.png'),optimize=True)
shell('Início','Visão geral','Seu sistema, jogos e tarefas em um único lugar')
rr(256,183,1162,104,P['elev'],P['border']);t(279,204,'Pronto para analisar',23,None,True);t(279,242,'Analise primeiro; aplique apenas o plano selecionado.',15,P['muted']);btn(1183,215,212,'Otimizar agora','main')
for i,(a,b,c,p) in enumerate([('CPU','28%','12 lógicos • exemplo',28),('GPU','61%','RX 6650 XT • exemplo',61),('RAM','46%','11 / 24 GB',46),('Disco','3%','Disco do sistema',3)]):card(256+i*292,305,280,136,a,b,c,p)
graph(256,460,730,250,'Atividade do sistema')
panel(1001,460,417,250,'Status do IGNITE',[('Agente','Ativo · exemplo'),('Perfil','Equilibrado'),('Drivers','2 ofertas · exemplo')])
rr(256,727,1162,115);t(274,739,'Ações rápidas',16,None,True)
for i,label in enumerate(['Abrir CPU','Debloat seletivo','Verificar drivers','Analisar processos','Limpeza','Aplicativos','Gaming + live','Recuperação']):
 x=273+(i%4)*284;y=761+39*(i//4);btn(x,y,269,label)

save('01_inicio')
shell('CPU','CPU','Topologia, atividade e ajustes separados',['Visão geral','Estacionamento','Energia','Tuning'])
for i,(a,b,c) in enumerate([('Núcleos físicos','6','12 processadores lógicos'),('Processos','142','32 com atividade'),('Clock','N/D','Sensor indisponível'),('Plano ativo','Equilibrado','Estado observado')]):card(256+i*292,238,280,125,a,b,c)
table(256,378,1162,431,'Processos com atividade',['Processo','CPU','RAM','Estado'],[('Jogo (exemplo)','18%','2,7 GB','Em execução'),('LIVE Studio (exemplo)','9%','1,8 GB','Em execução'),('IGNITE Agent','0,3%','37 MB','Monitorando'),('Outros processos','N/D','N/D','Consultar detalhes')],widths=[405,230,230,220],action='Abrir processos')
save('02_cpu')
shell('CPU','Estacionamento','Mapa real por CPU Sets; configuração separada',['Estacionamento','Visão geral','Energia','Tuning'])
rr(256,238,1162,300);t(280,259,'12 processadores lógicos • exemplo',20,None,True)
for i in range(12):
 x=280+(i%6)*182;y=310+(i//6)*89;rr(x,y,163,71,P['elev'],P['border']);t(x+14,y+11,'L%02d'%i,18,None,True);t(x+14,y+38,'Livre' if i<8 else 'Park',13,P['green'] if i<8 else P['warn'])
panel(256,554,565,269,'Estado e confirmação',[('Plano observado','Equilibrado'),('Ação separada','Prévia / compatibilidade')],'Revisar desestacionamento')
panel(837,554,581,269,'Persistência',[('Aplicado','N/D — protótipo'),('No próximo login','Revalidar antes de reaplicar')],'Ver histórico')
save('03_estacionamento')
shell('CPU','Energia','Perfis suportados, clonar e verificar',['Energia','Visão geral','Estacionamento','Tuning'])
table(256,238,1162,372,'Planos de energia',['Perfil','Origem','Estado','Operação'],[('Equilibrado','Windows','Ativo (exemplo)','Manter'),('Alto desempenho','Windows','Disponível se suportado','Prévia'),('Máximo desempenho CA','IGNITE','Candidato à homologação','Revisar')],widths=[365,260,305,212],action='Revisar plano')
panel(256,625,1162,188,'Preferências persistentes',[('Retorno após reinício','Revalidar plano, política e estado; nunca sobrescrever mudança externa')])
save('04_energia')
shell('CPU','Tuning','Controles nativos apenas em hardware compatível',['Tuning','Visão geral','Estacionamento','Energia'])
panel(256,238,565,325,'CPU • AMD Ryzen 5 2600',[('Monitoramento','SDK público: leitura'),('Overclock CPU','Não suportado'),('Undervolt CPU','Não suportado'),('Energia','Disponível na guia Energia')])
panel(837,238,581,325,'GPU • AMD RX 6650 XT',[('Provider','ADLX · verificar suporte'),('Preset de fábrica','Candidato, não homologado'),('Undervolt automático','Candidato, não habilitado'),('Persistência','Manual após revalidação')])
table(256,579,1162,236,'Histórico de tuning',['Operação','Resultado','Estado'],[('Consulta de capacidade','Exemplo','Aguardando hardware'),('Perfil salvo','Sem aplicação','Não verificado')],widths=[382,410,320])
save('05_tuning')
shell('Desempenho','Monitoramento','Dados contínuos • origem e idade em cada métrica',['Monitoramento','GPU','Memória','Processos','Diagnóstico avançado'])
for i,(a,b,c,p) in enumerate([('CPU','28%','Uso agregado',28),('GPU 3D','61%','Motor 3D',61),('VRAM','3,6 GB','Dedicada',45),('RAM','46%','11 / 24 GB',46)]):card(256+i*292,238,280,124,a,b,c,p)
graph(256,378,566,212,'CPU • últimos 60 s');graph(838,378,580,212,'GPU 3D • últimos 60 s',5)
table(256,606,1162,223,'Sensores',['Sensor','Valor','Fonte','Qualidade'],[('Temperatura GPU','N/D','ADLX','Não consultado'),('Clock CPU','N/D','Provider opcional','Sem amostra')],widths=[400,230,290,210])
save('06_monitoramento')
shell('Gaming','FPS e HUD','Captura externa, seleção de jogo e frametime',['FPS/HUD','Perfis','Carga simultânea','Latência','Benchmark'])
for i,(a,b,c) in enumerate([('FPS apresentado','144','Exemplo de sessão'),('1% low','91','Método declarado'),('P99 frametime','14,3 ms','Exemplo'),('Frames live','N/D','Fonte não disponível')]):card(256+i*292,238,280,125,a,b,c)
graph(256,379,750,277,'Frametime • ms',4)
panel(1022,379,396,277,'Configurar HUD',[('Alvo','Jogo selecionado'),('Modo','Janela externa'),('Overlay','Aguardando captura')],'Iniciar captura')
rr(256,672,1162,147);t(277,690,'Prévia do mini HUD',18,None,True);rr(278,729,820,65,P['side'],P['accent'],8);t(300,749,'FPS 144   •   CPU 28%   •   GPU 61%   •   RAM 46%   •   6,9 ms',18,None,True);btn(1169,740,225,'Personalizar HUD')
save('07_gaming_fps')
shell('Gaming','Carga simultânea','Regras por processo, compatibilidade e resultado real',['Carga simultânea','Perfis','FPS/HUD','Latência','Benchmark'])
card(256,238,380,126,'Jogo','144 FPS','Exemplo de captura');card(651,238,375,126,'Encoder','37%','Motor de vídeo');card(1041,238,377,126,'Perfil','Passivo','Sem mutação automática')
table(256,381,1162,323,'Processos e regras',['Processo','Papel','CPU','Regra','Estado'],[('Jogo (exemplo)','Foreground','18%','Normal','Monitorar'),('TikTok LIVE Studio','Live','9%','Preservar','Monitorar'),('Browser (exemplo)','Background','3%','Candidato','Prévia'),('Serviços críticos','Sistema','N/D','Protegido','Bloqueado')],widths=[320,220,155,220,208],action='Revisar regra')
rr(256,719,1162,98);t(278,739,'Benchmark A/B/C/D',18,None,True);t(278,770,'Compare overhead e qualidade da live com dados brutos.',14,P['muted']);btn(1181,744,214,'Abrir benchmark')
save('08_workload')
shell('Debloat','Debloat seletivo','Organize categorias, preserve exclusões e revise o plano',['Aplicativos','Recursos','Tarefas','Inicialização','Serviços','Privacidade','Temporários'])
table(256,238,1162,528,'Itens opcionais',['Seleção / item','Categoria','Risco','Estado'],[('☐  App opcional A','AppX','R2','Candidato'),('☑  Inicialização do app B','Startup','R1','Selecionado (exemplo)'),('☐  Serviço de terceiros','Serviços','R1','Requer dependências'),('—  Windows Update','Sistema','Protegido','Bloqueado'),('—  WebView2 Runtime','Dependência','Protegido','Bloqueado')],widths=[435,270,230,185],action='Revisar seleção')
btn(257,782,221,'Selecionar elegíveis');btn(492,782,144,'Limpar')
save('09_debloat')
shell('Aplicativos','Aplicativos instalados','Desinstalação oficial e estado após operação',['Todos','Removíveis','Sistema','Protegidos'])
table(256,238,1162,572,'Inventário de aplicativos',['Aplicativo','Tipo','Escopo','Capacidade'],[('Aplicativo de exemplo','Win32','Usuário','Removível'),('App de exemplo','MSI','Máquina','Reparar / remover'),('Microsoft Edge','Windows','Máquina','Modificar apenas'),('WebView2 Runtime','Componente','Máquina','Protegido'),('App Store de exemplo','AppX','Usuário','Removível')],widths=[430,260,240,210],action='Revisar remoção')
save('10_aplicativos')
shell('Drivers','Central de drivers','Inventário offline, ofertas oficiais e instalação por item',['Atualizações','Visão geral','Ausentes','Problemas','Histórico'])
for i,(a,b,c) in enumerate([('Dispositivos','38','Inventário ilustrativo'),('Ausentes','1','Código 28 • exemplo'),('Ofertas','2','WUA • exemplo')]):card(256+i*390,238,378,125,a,b,c)
table(256,378,1162,370,'Ofertas e ausências',['Seleção / dispositivo','Instalado','Oferta / fonte','Estado'],[('☐  Controlador de exemplo','N/D','WUA • exemplo','Ausente'),('☐  Adaptador de exemplo','1.0 exemplo','2.0 • WUA','Candidato'),('—  Dispositivo protegido','Atual','Sem oferta','Bloqueado')],widths=[396,245,285,215],action='Revisar item')
btn(256,765,248,'Verificar drivers','main');t(523,779,'Instalação somente após compatibilidade, aprovação e consentimento.',13,P['muted'])
save('11_drivers')
shell('Sistema','Sistema e diagnóstico','Preferências documentadas e estado real',['Privacidade','Registro','Diagnóstico'])
table(256,238,1162,570,'Configurações e diagnóstico',['Área','Capacidade','Estado','Ação'],[('Sugestões do Windows','Conforme edição','Candidato','Prévia'),('Auditoria e segurança','Protegida','Bloqueado','Somente leitura'),('Eventos operacionais','Log redigido','Disponível','Consultar'),('DPC / ISR','ETW autorizado','Sob demanda','Diagnosticar')],widths=[375,310,235,220],action='Abrir diagnóstico')
save('12_sistema')
shell('Recuperação','Recuperação','Histórico persistente, reversão e pós-verificação')
table(256,183,1162,628,'Ações e perfis',['Operação','Último estado','Durabilidade','Resultado'],[('Perfil energia','Exemplo • data','Durável','Verificado (exemplo)'),('Regra de processo','Exemplo • data','Sessão','Expirada'),('Tuning GPU','Exemplo • data','Manual','Bloqueado'),('Desinstalação','Exemplo • data','Irreversível','Histórico')],widths=[345,300,260,200],action='Revisar restauração')
save('13_recuperacao')
shell('Configurações','Segundo plano','Agente de sessão, inicialização e recuperação',['Segundo plano','Aparência','Atualizações'])
table(256,238,1162,552,'Preferências',['Configuração','Estado ilustrativo','Comportamento'],[('Iniciar com Windows','Desligado','Opt-in no login'),('Minimizar ao fechar','Ligado','Bandeja'),('Reaplicar perfis seguros','Desligado','Revalidação e consentimento'),('Monitoramento em segundo plano','Ligado','Amostragem adaptativa'),('Som e splash','Desligado no login','Sem roubar foco'),('Tuning físico no boot','Bloqueado','Aplicação manual')],widths=[470,300,345],action='Salvar preferências')
save('14_segundo_plano')
shell('Configurações','Atualizações','Canal, versões e instalação verificada',['Atualizações','Aparência','Segundo plano'])
rr(256,238,1162,220);t(279,262,'Canal não configurado',25,None,True);t(279,307,'Versão local: 4.0.0-dev • exemplo',17,P['muted']);t(279,348,'Hospedagem e certificado requeridos antes do release público.',15,P['muted']);btn(279,391,214,'Verificar atualização','off')
table(256,476,1162,338,'Preferências de atualização',['Configuração','Estado','Política'],[('Consulta automática','Configurável','No máximo 1/dia'),('Download automático','Desligado','Opt-in'),('Instalar e reiniciar','Bloqueado','Assinatura + consentimento')],widths=[435,250,400])
save('15_atualizacoes')
shell('Configurações','Aparência','Quatro temas em todas as telas',['Aparência','Segundo plano','Atualizações'])
for i,(label,bg,fg,ac) in enumerate([('Roxo nativo','#171326','#F5F3FF','#7443DC'),('Escuro','#1B1D20','#F3F4F6','#D6DAE0'),('Claro','#FFFFFF','#18202C','#303B4C'),('Alto contraste','#000000','#FFFFFF','#FFFFFF')]):
 x=256+292*i;rr(x,238,280,252,bg,P['accent']);t(x+18,258,label,17,fg,True);d.rounded_rectangle((x+16,304,x+264,348),8,fill=ac);t(x+36,317,'Aplicar tema',14,'#000000' if i in [1,3] else '#FFFFFF',True);d.rectangle((x+17,372,x+263,465),outline=fg,width=1);t(x+27,390,'Amostra de tabela',13,fg)
panel(256,508,1162,282,'Acessibilidade',[('Movimento reduzido','Sistema'),('Alto contraste Windows','Prevalece'),('Som inicial','Desligado')],'Salvar preferências')
save('16_aparencia')
shell('Configurações','Atualização disponível','Exemplo de estado após publicação válida e verificação',['Atualizações','Aparência','Segundo plano'])
rr(256,238,1162,220);t(278,260,'IGNITE 4.0.1 • exemplo',27,None,True);tag(278,306,'Manifesto verificado (exemplo)');t(278,350,'Canal estável  •  win-x64  •  versão ilustrativa',16,P['muted']);btn(278,392,220,'Baixar atualização','main')
panel(256,476,565,338,'Notas da versão',[('Correções','Estabilidade e monitoramento'),('Download','0 / 48 MB • exemplo'),('Instalar','Após assinatura e consentimento')])
panel(837,476,581,338,'Antes de instalar',[('Sessão de jogo/live','Aguardar encerramento'),('Dados','Backup consistente'),('Assinatura','Revalidar pacote no helper')])
save('18_update_oferta')
shell('Drivers','Revisar atualização','Oferta fictícia • operação individual autorizada',['Atualizações','Visão geral','Ausentes','Problemas','Histórico'])
panel(256,238,565,333,'Oferta selecionada',[('Dispositivo','Controlador de exemplo'),('Fornecedor','WUA / fabricante'),('Versão','2.0 • exemplo'),('Identidade','Verificar hardware ID/revision'),('Reinício','Pode ser necessário')])
panel(837,238,581,333,'Compatibilidade e limites',[('Assinatura','Só após verificação WUA'),('Homologação','Requer evidência por dispositivo'),('Backup','Quando suportado'),('Estado','Candidato • não instalado')])
rr(256,588,1162,222);t(279,609,'Revisão e consentimento',23,None,True);t(279,652,'Confirme EULA, snapshot, efeitos e reinício; não force driver.',16,P['muted']);t(279,692,'Sem suporte ou assinatura: ação bloqueada.',15,P['warn']);btn(1173,751,220,'Instalar se elegível','off')
save('19_driver_revisao')
shell('CPU','Revisar tuning GPU','Exemplo de fluxo condicionado à capacidade ADLX',['Tuning','Visão geral','Estacionamento','Energia'])
panel(256,238,565,310,'GPU detectada',[('Modelo','RX 6650 XT • exemplo'),('Operação','Preset oficial / auto tuning'),('Capacidade','N/D — verificar driver'),('Estado anterior','N/D — releitura obrigatória')])
panel(837,238,581,310,'Gates obrigatórios',[('Fábrica e limites','Verificar SDK/temperatura'),('Homologação','Não comprovada'),('Jogo/live','Deve estar inativo'),('Restaurar','Método oficial verificado')])
rr(256,567,1162,250);t(279,590,'Aplicação experimental',23,None,True);t(279,635,'Não existe ganho garantido; alterações podem causar instabilidade.',16,P['muted']);t(279,674,'Aplicar no login: bloqueado. Validar após operação e driver reset.',16,P['warn']);btn(1169,758,224,'Aplicar se elegível','off')
save('20_tuning_revisao')
im=Image.new('RGB',(W,H),P['bg']);d=ImageDraw.Draw(im);t(45,45,'IGNITE 4.0  /  HUD e bandeja',33,None,True);t(45,96,'Protótipo • dados ilustrativos • janela externa, sem injeção',18,P['muted'])
rr(45,164,1350,350,P['elev'],P['border'],12);t(68,188,'Prévia sobre ambiente de trabalho',20,None,True)
rr(90,245,715,205,P['side'],P['accent'],10);t(110,264,'IGNITE  ·  Captura ativa (exemplo)',15,P['accent'],True);t(110,301,'144 FPS',37,None,True);t(320,315,'6,9 ms  •  1% low 91',21,P['muted'],True);t(110,365,'CPU 28%   GPU 61%   RAM 46%   VRAM 3,6 GB',18,None,True);t(110,416,'Modo externo • click-through opcional',13,P['muted'])
rr(965,235,395,250,P['side'],P['border'],10);logo(985,252);t(1030,258,'IGNITE  •  Agente',18,None,True)
for i,lab in enumerate(['Abrir IGNITE','Mostrar / ocultar HUD','Pausar monitoramento','Sair do agente']):t(988,306+i*39,lab,15,P['muted'])
rr(45,545,1350,249,P['card'],P['border'],12);t(68,568,'Compatibilidade',20,None,True);t(68,613,'Janela ou borderless: HUD externo quando permitido.',17,P['muted']);t(68,654,'Tela cheia exclusiva / anti-cheat: ocultar e usar mini janela ou bandeja.',17,P['muted']);t(68,695,'Sem hook de renderização, sem injeção e sem driver adicional.',17,P['green'])
save('21_hud_bandeja')
# splash storyboard, not a real animation
im=Image.new('RGB',(W,H),P['bg']);d=ImageDraw.Draw(im);t(42,42,'IGNITE 4.0  /  Inicialização',33,None,True);t(42,89,'Storyboard • protótipo • duração adaptativa, sem atraso artificial',17,P['muted'])
for i,label in enumerate(['1 · Entrada','2 · Órbita','3 · Pronto']):
 x=45+i*455;rr(x,162,430,540,P['card'],P['border'],16);t(x+25,188,label,19,None,True);logo(x+134,300,3);t(x+107,450,'IGNITE',37,None,True);rr(x+50,530,330,8,P['elev'],P['elev'],4);rr(x+50,530,100+i*112,8,P['accent'],P['accent'],4);t(x+50,563,['Carregando interface','Inicializando providers','Abrir painel'][i],14,P['muted'])
t(45,754,'No login em segundo plano: sem splash, sem som, sem abrir janela.',19,P['muted'])
save('17_splash_storyboard')
names=sorted(A.glob('*.png')); names=[p for p in names if p.name!='00_atlas.png']
thumbw=420;thumbh=263;cols=3;rows=math.ceil(len(names)/cols)
atlas=Image.new('RGB',(3*thumbw+64,90+rows*(thumbh+43)),P['bg']);ad=ImageDraw.Draw(atlas);ad.text((24,18),'IGNITE 4.0 • ATLAS VISUAL',font=font(32,True),fill=P['fg'])
for i,p in enumerate(names):
 x=20+i%cols*(thumbw+15);y=80+i//cols*(thumbh+43);a=Image.open(p).resize((thumbw,thumbh));atlas.paste(a,(x,y));ad.text((x,y+thumbh+5),p.stem.replace('_',' '),font=font(16,True),fill=P['fg'])
atlas.save(A/'00_atlas.png',optimize=True)
print(len(names),'individual mockups + atlas')
