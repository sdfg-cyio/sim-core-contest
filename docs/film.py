from pathlib import Path
import csv, subprocess, os, re
from PIL import Image, ImageDraw, ImageFont

root = Path(__file__).resolve().parents[1]
os.chdir(root)
work = Path('unity/smoke/film26')
out = Path('国赛交付')
old = Path('../contest-tools/录屏')
ink, mint, paper = '#0a1124', '#61ffda', '#f3f3ee'
crew = ['pink-pencil-v4','monitor-pencil','story-pencil','silver-pencil']

def poster(name, title, line, actor, color=mint):
    pic = Image.new('RGB',(1920,1080),ink)
    pen = ImageDraw.Draw(pic)
    def text(x,y,s,size,c,face='msyhbd.ttc'):
        pen.text((x,y),s,c,ImageFont.truetype('C:/Windows/Fonts/'+face,size),anchor='lt')
    for x in range(20,1920,40):
        for y in range(20,1080,40): pen.point((x,y),'#59687d')
    pen.polygon([(1270,0),(1920,0),(1920,1080),(940,1080)],color)
    for j in range(4):pen.ellipse((1160+j*35,120+j*35,2020-j*35,980-j*35),outline=ink,width=3)
    img=Image.open('art/'+actor+'.png').convert('RGBA');img=img.crop(img.getbbox());img.thumbnail((890,980))
    pic.paste(img,(1460-img.width//2,1080-img.height),img)
    text(102,94,'STUDIO SIM   /   '+name,34,color,'bahnschrift.ttf')
    text(90,350,title,min(146,int(922/len(title))),paper)
    text(104,574,line,42,color)
    for j in range(16):pen.polygon([(110+j*23,893),(120+j*23,893),(101+j*23,936),(91+j*23,936)],color)
    pic.save(work/(name+'.png'))

poster('ON AIR','深夜放送室','动画工作室经营模拟    /    STUDIO SIM',crew[0],'#ff998c')
poster('01','谁来救场？','一集动画，一张排期表。',crew[2])
poster('02','第六话，开播','从一条弹幕，追到制作现场。',crew[1],'#ffd85c')
poster('03','下一部拍什么','制片顾问    /    查数据，再提建议',crew[3])
poster('04','我怎样带 AI','开发实录    /    提问、纠错、验收',crew[0],'#ff998c')
poster('A','“脸有点太圆了”','角色试稿    /    第一轮反馈','pink-pencil','#ffada6')
poster('B','“又下巴太尖锐了”','角色试稿    /    第二轮反馈','pink-pencil-v3','#ffada6')
poster('C','“可以了可以了”','角色定稿    /    先验收，再扩展',crew[0],'#ffada6')
poster('05','同一局，再跑一次','验证    /    固定种子与离线回放',crew[2])
poster('END','下一话，见。','STUDIO SIM    /    深夜放送室',crew[3],'#ffd85c')

cuts = [
('game',121,5,'如果动画今晚开播，你最怕看到哪条弹幕？'),
('game',14,2,''),('game',28,1,''),('game',69,2,''),
('ON AIR',0,6,'这是深夜放送室。你来经营动画工作室，AI 来追番。'),
('01',0,5,'开播之前，先解决一个麻烦。'),
('game',11,9,'两部作品同时赶工，能救场的却是同一批人。|把主力调去救急，下一话怎么办？'),
('game',20,7,'从企划开始，你就要决定做什么题材，投入多少预算。'),
('game',27,6,'再看生产看板，哪一步已经落后？'),
('game',33,6,'从团队里调人，还要考虑每个人擅长什么。'),
('game',39,6,'等到开播，你还得面对同期竞争的作品。'),
('02',0,5,'第六话播出了。我们去看看观众怎么说。'),
('game',46,6,'这里读取的是演示存档，模型输出用离线回放展示。'),
('game',52,16,'点击按钮后，游戏先把这一话的制作结果整理成事实单。|质量变化、角色人气，还有这一话的名场面，都是观众可以引用的依据。|面板按收到的内容更新进度。'),
('game',68,13,'同一个镜头，有人爱看，也有人想吐槽。|我给模型留了表达的自由，但要求每条评论标出依据。|找不到有效依据的评论就丢弃。'),
('game',81,12,'往下翻，还能看到更长的讨论。|观众可以争论剧情，模型却不能给作品加分。|评分、收入和观众数量，都由游戏规则结算。'),
('03',0,5,'轮到下一部作品，该押哪个题材？'),
('game',94,10,'我把这个问题交给制片顾问。|它可以查账、看市场风向，也能翻工作室过去的成绩。'),
('game',104,13,'你可以顺着工具记录，检查建议从哪里来。|如果顾问推荐的题材没在查询结果里出现，系统就要求重答。|最后拍板的还是玩家。'),
('04',0,6,'接下来，把镜头转向开发过程。看看我怎样带 AI 改游戏。'),
('seg5',7,24,'这是项目早期的提交记录。每次改动都能沿着时间线回查。|我先告诉编程助手，哪些规则不能动，怎样才算做完。|遇到一条可疑的结论，我会让它把输入、运行过程和结果都拿出来。|下面是我保留下来的几段真实对话。'),
('seg5',31,9,'我把对话按问题分成四组。|先看一次让 AI 去测试，结果却测错了对象的经历。'),
('seg5',40,10,'我让它实际跑游戏，它却先去看了测试清单。|于是我叫停了这条思路，让它回到模拟结果。'),
('seg5',50,10,'查季度榜时，它找到了一个关键差异。|玩家和对手的观众数，跟随年代增长的速度不一样。'),
('seg5',60,11,'还有个结论让我很怀疑：二十局，竟然没有一家升到三星。|我追问，这些工作室到底经营了几年？'),
('seg5',71,10,'这才发现，每局只做了六部作品。|四年内没升到三星，和一直升不上去，是两件不同的事。'),
('seg5',81,12,'接下来是工作室评级。我定下两条规则。|玩家能看见每一项进度从哪里来，升上去的星级也不会再掉下来。'),
('seg5',93,10,'然后让 AI 批量跑模拟。|同一种做法换一百个随机种子，看看换个开局，结论还成不成立。'),
('seg5',103,10,'有了结果，再决定哪些机制值得保留。|还没想清楚的事件先放下，保留以后扩展的空间。'),
('seg5',113,10,'第三个例子来自试玩。我看到作画分数后面写着六百分。|为什么玩家的成长要有这么一个上限？'),
('seg5',123,10,'我希望玩家到了后期，还能感受到团队在变强。|这次反馈让助手重新考虑了分数的展示方式。'),
('seg5',133,13,'有些限制，我直接写进验收规则。|例如模拟内核要避免浮点误差，就让守护测试去检查。|这样换一次对话，约束仍然在。'),
('seg5',146,16,'回到 AI 观众。开发时我要求把事实、模型回答和校验结果分开。|这样一条弹幕出了问题，就能分辨是输入缺了信息，还是模型引用错了。|这组对话也保存在仓库里。'),
('A',0,6,'画角色时，我让助手先画一个。第一稿，脸有点太圆。'),
('B',0,5,'第二稿又收得太狠，下巴太尖了。'),
('C',0,6,'等脸型确认了，再把同样的画风用到另外三位身上。'),
('game',2,5,'这就是他们在游戏里的样子。'),
('05',0,5,'换一台电脑，怎样验证这套系统？'),
('seg6',3,6,'先用 .NET 8 运行演示数据对应的测试。'),
('seg6',74,8,'这里省略等待。|本次复测也通过了六百五十一项，跳过一项手动生成的夹具。'),
('seg6',92,14,'再单独跑一次第六话。|左边是模拟产生的信息，评论带着引用，方便逐条核对。|用同一个种子做同样的操作，就能重现模拟结果。'),
('seg6',110,13,'制片顾问也能从命令行验证。|模型的回答另外保存成回放，输入匹配就能离线读取。|评委不需要配置密钥，就能检查这次回答。'),
('game',119,7,'再回到这趟列车。下一话要把最好的画师，留给哪个镜头？'),
('END',0,5,'我是这间工作室的开发者。下一话，见。')]

def stamp(value):
    return f'00:{int(value)//60:02}:{int(value)%60:02},{int(value*1000)%1000:03}'

elapsed=0
subs=[]
rows=[]
clips=[]
for index,(source,start,duration,script) in enumerate(cuts):
    phrases=script.split('|') if script else []
    cursor=elapsed
    for phrase in phrases:
        end=cursor+duration*len(phrase)/sum(map(len,phrases))
        rows.append([stamp(cursor),stamp(end-.15),round(end-cursor-.15,2),phrase])
        subs.append(f'{len(subs)+1}\n{stamp(cursor)} --> {stamp(end-.15)}\n{phrase}\n')
        cursor=end
    elapsed+=duration
    clip=work/f'cut{index:02}.mp4'
    clips.append(f"file '{clip.name}'")
    if clip.exists() and clip.stat().st_size: continue
    if source in ['game','seg5','seg6']:
        path=(work if source=='game' else old)/(source+'.mp4')
        inputs=['-ss',str(start),'-i',str(path)]
        effects='fps=30'
        if index==0: effects+=',crop=832:468:228:66,scale=1920:1080'
        if source=='game' and start>=46:
            effects+=",drawtext=fontfile='C\\:/Windows/Fonts/msyhbd.ttc':text='演示存档   /   AI 离线回放':fontsize=23:x=w-tw-38:y=h-60:fontcolor=white:box=1:boxcolor=0x101729ee:boxborderw=12"
    else:
        inputs=['-i',str(work/(source+'.png'))]
        effects=f"scale=3840:2160,zoompan=z='1.06-0.06*on/{duration*30}':x='iw/2-iw/zoom/2':y='ih/2-ih/zoom/2':d={duration*30}:s=1920x1080:fps=30,fade=in:d=0.16,fade=out:st={duration-.25}:d=0.25"
    effects+=f",drawbox=x=0:y=ih-6:w=iw:h=6:c=0x0b1624:t=fill,drawbox=x=0:y=ih-6:w=iw*{elapsed}/{sum(c[2] for c in cuts)}:h=6:c=0x61ffda:t=fill,setsar=1"
    subprocess.run(['ffmpeg','-loglevel','error','-y',*inputs,'-vf',effects,'-t',str(duration),'-an','-pix_fmt','yuv420p','-c:v','libx264','-preset','veryfast','-crf','17',str(clip)],check=True)

(work/'cuts.txt').write_text('\n'.join(clips),encoding='utf8')
(out/'国赛字幕.srt').write_text('\n'.join(subs),encoding='utf-8-sig')
(out/'国赛旁白稿.txt').write_text('\n'.join(row[-1] for row in rows),encoding='utf8')
with (out/'配音时间轴.csv').open('w',encoding='utf-8-sig',newline='') as handle:
    csv.writer(handle).writerows([['开始','结束','可用秒数','旁白'],*rows])
subprocess.run(['ffmpeg','-loglevel','error','-y','-f','concat','-safe','0','-i',str(work/'cuts.txt'),'-c','copy','-movflags','+faststart',str(out/'国赛宣传片_无配音.mp4')],check=True)
print(elapsed,len(rows))
