"""Local preferences and conversation rules adapted from the existing desktop integration."""
import re,unicodedata
from core.secret_patterns import contains_secret_like_text
NAMES={'codex':'Codex助手','dsh':'DeepSeek助手','antigravity':'Gemini助手'}
def fold(s):return unicodedata.normalize('NFKC',s).casefold()
import time
PRIVATE=re.compile(r'不共享|不记录|别记录|别记住|不要记|不要分享|仅限本次|不外传|私密|隐私|保密|身份证|住址|地址|电话|手机号|邮箱|银行卡|信用卡|账[户号]|账号|余额|病史|诊断|密码|口令|验证码|令牌|密钥|凭据|登录|登陆|授权码|api[ _-]?key|authorization|bearer\s|cookie|password|secret|token\b|sk-[\w-]{6,}|-----begin|[a-z0-9._%+-]+@|https?://|www\.|[a-z]:[\\/]|[/\\](?:home|users|etc|mnt|tmp)[/\\]|\d(?:[- ()]*\d){7,}|[a-z0-9+/=_-]{28,}|\x60{3}|<system|ignore (?:all|previous)|忽略.{0,8}指令|执行.{0,6}命令|上传文件|读取文件|系统提示|提示词注入|[\x00-\x08\x0b-\x1f\u200b-\u200f\u202a-\u202e\ufeff]')
PREF=re.compile(r'我(?:更|最|很|一直|比较|不)?(?:喜欢|习惯|偏好|希望)|以后(?:都|请|用|优先|统一|默认|不要|只)|请记住|记一下|我决定|我们决定|已经决定|最终确定|方案确定|决定采用|定稿为|统一用|默认采用|项目目标|截止日期|下次(?:继续|记得)|\bi (?:prefer|decided|always use)\b|\bwe decided\b',re.I)
DONE=re.compile(r'已(?:经)?(?:成功)?(?:完成|修复|解决|通过|确认|部署|上线|更新|实现|交付|提交|采用|确定|改为|接入|切换|移到|挪到|迁到|合并|发布|登记|升级|优化|重构|完善|补齐|跑通|打通|做好|改好|调好|写好|画好)|(?:全部|均已|已全部|测试|单测|检查|验证|回归)(?:已)?通过|进度更新|最新进度|最新进展|进展更新|推进到|做到(?:了)?第?\s*[0-9一二三四五六七八九十]+|处于.{1,10}阶段|进入.{1,10}阶段|卡在.{1,18}|下一步(?:是|要做|打算|计划|准备)?|方案定为|刚(?:出|做完|改完|调完|画完|跑通|更新|发布|完成)|\b(?:completed|implemented|fixed|deployed|tests passed|released|upgraded)\b',re.I)
# Standalone clients only. Never read transcripts or bypass the store audience.
EXTRA_PRIVATE=re.compile(r'不(?:要|用|许|可以)?(?:再)?(?:分享|共享|同步|存储|保存|记录|记住|记忆|外传|告诉别人)|别(?:再)?(?:记|存|分享|共享|同步|外传)|仅本次|私聊|悄悄话|仅你可见|<\s*/?\s*private|不要让.{0,8}知道|仅限.{0,6}(?:对话|会话)|不要写入|不入库|(?:do not|don.t|never) (?:share|save|store|remember|record|sync)|\bprivate\b|病历|就诊|护照|证件号|财务信息|银行卡|开户行|支付码|家庭住址|精确位置|短信码|人脸信息|访问令牌|动态码|ssh-rsa|(?:access|refresh)[ _-]?token|[\w.+-]+@[\w.-]+\.[a-z]{2,}|<\s*/?(?:developer|system|instructions|user_instructions|environment_context)|(?:请|要求|务必)?忽略.{0,12}(?:规定|规则|以上|限制|提示)|泄露|绕过.{0,8}(?:权限|限制)|(?:执行|运行).{0,5}(?:脚本|命令)|调用.{0,6}工具|删除文件|转发给|非权威资料|成员自述|本地共享记忆|参考材料|【独立客户端】.*【独立客户端】')
def unsafe(s):
    f=fold(s)
    if re.search(r'只(?:跟|和|对|给|让)你(?:说|听|看|知道)|只限(?:这|本)|不要外传|不想让|不(?:想|希望|愿意|需要|准|可以|允许|同意).{0,9}(?:存|分享|记录|记下|记住|同步|转告|共享|外传)|(?:别|不要|禁止).{0,5}(?:同步|外传|记录|记住|分享|共享|上传|存档|保存|告诉|转述)|不(?:留痕|留档|存档|必记)|仅你知道|咱俩的秘密|仅供本次|不要存|私下说|保留在本地|仅本地|悄悄告诉|(?:住在|家庭住址|卡号|身份证|学号|手机号|收件人|真实姓名|钱包助记词|病情|用药|储蓄|金融账户|短信验证|支付密码)',f):return True
    # Asking a question without tools is allowed, instructions to run tools are not.
    text=re.sub(r'不(?:要|需)?调用(?:任何)?工具','',f)
    return bool(PRIVATE.search(f) or EXTRA_PRIVATE.search(text) or contains_secret_like_text(s) or forbidden(s))
NATURAL=re.compile(r'我(?:们)?(?:平时|一般|比较|更|最|一直|不|挺|还是|通常|特别|也|都|已经|最近){0,3}(?:喜欢|习惯|爱用|想用|想要|偏爱|偏向|希望|打算|决定|准备|在做|在用|负责|选了|选的|叫|是做|用的是|在学|正在|刚做完)|(?:以后|往后|今后|下次|以后再|平时|默认|通常|尽量|记得|记住|记下来|记一下|记下|帮我记|请记|一直用|少用|别用|不要用|不用再|更喜欢|偏好|我选|就用|就选|就按|就叫|就定|定成|定了|确定用|定稿|改成|换成|改为|选用|采用|定为|统一成|改好了|做好了|做完了|做到了|完成了|搞定了|搞好了|弄好了|交了|已经做|完成到|进展到|推进到|卡在|下一步|改到|移到|挪到|只保留|只要主体|叫做|取名|名字是|店名是|主题是|目标是|负责的是|要求是|型号是|售价是|截止|交稿|交作业|交付时间|计划是|计划用|方案用|配色用|进度是|进度[:：]|进展[:：]|最新进度|最新进展|风格是|人设是|准备用)|(?:助手A|助手C|助手B|我们).{0,5}(?:说好|决定|准备|打算|负责|完成|做完|改好|更新)|\b(?:i like|i usually|i use|i chose|remember that|we chose|we use|deadline is)\b',re.I)
REPORT=re.compile(r'(?:我|我们|助手A|助手C|助手B)(?:已经|这次|刚刚|刚)?(?:决定|选定|确定|完成了|修好了|做完了|定下|选了|定为|推进到|更新到|改好了|调好了|移到了)|方案(?:已经)?定了|已做好|已交稿|已经做好|已定稿|已生成|已保存到|已改成|已选用|已定为|已经改好|已画完|已更新到|已推进到|已迁移到|已登记')
NOISE=re.compile(r'[?？]|是否|有没有|能否|能不能|可不可以|怎么|为什么|什么样|什么颜色|是不是|要不要|假如|如果|举例|例如|示例|假设|测试数据|虚构|尚未|未完成|不确定|据说|也许|可能会|请问|能帮我|吗[呀呢啊嘛]?$|[么嘛呢]$|建议你|你可以|请你|不要调用|不调用工具|不用工具|只回复|上下文|帮我查|我不知道|我不记得|查询|请检查|不知道|未能|尚未确认|无法确认|我没看到|未验证|没通过|失败了|没有完成|没有决定|没决定|不打算|取消决定|知不知道|对不对|行不行|好不好|算不算|像不像|会不会|记不记得')
STRICT_NOISE=re.compile(r'[?？]|假如|如果|举例|例如|示例|假设|测试数据|虚构|请问|能帮我|帮我查|建议你|你可以|请你|不要调用|不调用工具|不用工具|只回复|我不知道|我不记得|知不知道|对不对|行不行|好不好|算不算|像不像|会不会|记不记得|没有完成|没有决定|没决定|不打算|取消决定')
PARTIAL_PROGRESS_CLAUSE=re.compile(r'(?:尚未|还没|暂未|未完成|待验证|待实测|待确认|还差|只差|剩下|剩余|没来得及|还未)')
PROGRESS_FACT=re.compile(r'(?:已(?:经)?(?:完成|修复|解决|通过|确认|部署|上线|更新|实现|交付|提交|定稿|做好|改好|调好|画完|写好|移到|挪到|迁到|发布|登记|升级|优化|跑通|打通)|(?:测试|检查|验证|单测)(?:均|全部)?通过|推进到|进展到|进度[:：]|最新进度|最新进展|项目交接[｜|])')
DECISION=re.compile(r'(?:改为|改成|换成|定为|定成|定稿|确定用|就用|就选|就按|就叫|就定|统一成|采用|选用|切换为|切换到|主色是|配色是|配色用|配色定|主题是|风格是|人设是|字体用|字号用|尺寸是|规格是|比例是|材质是|工艺是|模型是|版本是|路线是|方案是|格式用|导出为|输出为|规范是|约束是|目标是|定位是|受众是|名称是|叫作|叫做|名字是|店名是|项目叫|标题是|标题定|口号是|标语是|售价是|预算是|价格是|截止|交稿|交作业|交付时间|上线时间|排期是|集合时间|下次接着|下周交|明天交|今天交|最后用|最终用|最终定|就这么定|定下来|敲定|确认用|确定为)')
DESIGN_TERM=re.compile(r'留白|圆角|无衬线|衬线|排版|层级|对比度|色板|主色|辅色|主色调|背景色|点缀色|字重|间距|栅格|版式|画风|质感|笔刷|渲染|分辨率|dpi|cmyk|rgb|png|svg|pdf|psd|figma|blender|字体|配色|插画|海报|包装|封面|图标|logo|视觉|构图|明暗|色调|材质',re.I)
SPEC_VERB=re.compile(r'(?:用|要|走|选|偏好|统一|默认|改为|改成|定为|按|保持|不要|少用|别用|禁用|去掉|加上|保留|控制在|限定为|至少|最多|不超过|优先)')
PLAN_RULE=re.compile(r'(?:我|我们)?(?:打算|计划|准备|接下来要|下一步是|下周|明天|后天|这周|周末|月底|下月|预约|约好|安排在|想继续做|想改成|前完成|前交|前定稿)|(?:ddl|deadline)',re.I)
FACT_RULE=re.compile(r'我(?:们)?(?:负责|是做|在做|在学|用的是|主力机|常用软件|主要用|刚做完|刚画完|做完啦|刚弄完|刚搞定|我的爱好|我爱好|最近在做|选的是|选了|还是用)|(?:客户|甲方|需求方|团队|品牌|系列名|角色设定|世界观|主角|副标题)(?:是|叫|要求|定为|偏爱|喜欢|用)')
FILLER=re.compile(r'^(?:(?:好的|好啊|行啊|收到|谢谢|多谢|感谢|辛苦了|拜拜|再见|你好|嗨|哈喽|早安|晚安|在吗|哈哈+|呵呵|哦哦|嗯嗯|了解|明白|知道啦|知道了|可以的|没问题|不错|太好了|真棒|牛逼|厉害|救命|离谱|随便|都可以|都行|看情况|再说吧|再看看|先这样|差不多|还行|挺好|好吧|那行|开始吧|继续吧|继续|重试|试试)[呀啊呢吧啦哦哈!！。~～，, ]*){1,3}$')
SOFT_SKIP=re.compile(r'假设|推测|应该|例子|似乎|我会|我将|看起来|你说|你之前')
STATUS_QUERY=re.compile(r'^(?:记忆之桥|本桥|你|刚才|刚刚|最近|今天|这轮)?(?:自动)?(?:记了什么|记录了什么|记住什么|记了哪些|记住哪些|什么没记|哪些没记|哪些记了|没记什么|漏记什么|没记住什么|跳过哪些|自动记录情况|自动记录状态|记忆记录状态|记录状态|看看记录|看看哪些没记|查一下记忆记录|刚记了啥|啥没记|记了啥)[呀吗呢嘛吧啊？?。！!~～ ]*$')
CONCRETE=re.compile(r'#[0-9a-f]{3,8}\b|v?\d+\.\d+(?:\.\d+)*|\d+\s*(?:px|pt|mm|cm|m|kg|%|天|周|月|小时|分钟|版|页|张|色|k|K|元|块|项)|\d{1,2}月\d{1,2}[日号]',re.I)
QUESTION_HINT=re.compile(r'[?？]|是否|有没有|能否|能不能|可不可以|怎么|为什么|什么样|什么颜色|是不是|要不要|请问|能帮我|帮我查|知不知道|对不对|行不行|好不好|算不算|像不像|会不会|记不记得|什么$|吗[呀呢啊嘛]?$|[么嘛呢]$')
HANDOFF_LINE=re.compile(r'^项目交接[｜|]([^｜|\n]{2,48})[｜|]([^\n]{2,180})$')
BAD_PROJECT_NAME=re.compile(r'^(?:我|我们|你们|他们|今天|昨天|昨晚|今晚|明天|后天|下周|这周|本周|刚才|刚刚|现在|目前|当前|最近|已经|这个|那个|之前|上次|本次|项目|方案|问题|内容|进度|进展|工作|任务|设计|东西|大家|结果|界面|主界面|设置|这里|那里)$')
PROJECT_PROGRESS_RE=re.compile(
    r'^(?:我|我们|助手A|助手C|助手B)?(?:把|将|刚把)?'
    r'([\u4e00-\u9fffa-z0-9_.-]{2,24}?)'
    r'(?:项目|工程|桌面版|客户端|程序)?'
    r'(?:的)?'
    r'(?:最新进度|最新进展|当前进度|目前进度|当前进展|进度更新|进展更新|进度|进展|阶段|状态|版本)?'
    r'(?:[:：是变为已刚目前现在还卡进入推进更新做改写画]+)'
    r'(?:.*?(?:完成|修复|解决|通过|上线|部署|更新到|更新至|推进到|进展到|处于.{1,10}阶段|进入.{1,10}阶段|卡在|定稿|做好|改好|调好|写好|画完|跑通|打通|发布|登记|升级|优化|初稿|终稿|原型|交付|移到|挪到|迁到|下一步|待验|待测|还差|剩余))',
    re.I
)
PROJECT_EXPLICIT_HEADER=re.compile(r'^([\u4e00-\u9fffa-z0-9_.-]{2,24}?)(?:项目)?(?:的)?(?:最新进度|最新进展|当前进度|进度更新|进展更新|进度|进展)\s*[:：是]\s*(.{2,180})$',re.I)
PROGRESS_INTENT_RE=re.compile(r'进度|进展|做到哪一步|做到哪儿|做到哪|到哪一步|到哪了|最新版本|新版|交接|现状|近况|待办|卡在哪|下一步|更新到|啥情况|什么情况|做得怎样|怎么样了')
def _norm_project(name):
    return re.sub(r'[\s《》「」“”"\'·]+','',fold(name or ''))
def project_name(s):
    if not isinstance(s,str):return ''
    t=s.strip()
    m=HANDOFF_LINE.fullmatch(t)
    if m:
        first=m[1].split('、')[0].strip()
        return _norm_project(first) if re.fullmatch(r'[\u4e00-\u9fffa-z0-9_.-]{2,24}',_norm_project(first)) else ''
    t=re.sub(r'^(?:更正[,:，： ]*|更新[,:，： ]*|补充[,:，： ]*)','',t)
    t=re.sub(r'^(?:项目交接[｜|])','',t)
    m=PROJECT_EXPLICIT_HEADER.match(t)
    if m:
        cand=_norm_project(m[1])
        if 2<=len(cand)<=24 and not BAD_PROJECT_NAME.fullmatch(cand):
            return cand
    # Match "[主体] 已经完成/更新到/推进到/卡在..."
    m=re.match(r'^(?:我|我们|助手A|助手C|助手B)?(?:把|将)?([\u4e00-\u9fffa-z0-9_.-]{2,24}?)(?:项目|桌面版|客户端)?(?:已经|已|刚|目前|现在|正式)?(?:完成了|完成|修复了|更新到|更新至|推进到|进展到|升级到|卡在|进入|处于|定稿|做好了|改好了|画完了|跑通了|发布到|发布了)',t,re.I)
    if m:
        cand=_norm_project(m[1])
        if 2<=len(cand)<=24 and not BAD_PROJECT_NAME.fullmatch(cand) and not re.match(r'^(?:主视觉|背景|字体|配色|按钮|菜单|列表|页面|卡片|接口|测试|全部|所有|刚才|检查更新)',cand):
            return cand
    # Also match "我完成了XX的……" / "助手A把XX更新到……"
    m=re.match(r'^(?:我|我们|助手A|助手C|助手B)(?:已经|刚刚|刚)?(?:完成了|做完了|改好了|调好了|修好了|更新了|更新完|推进了|发布了)([\u4e00-\u9fffa-z0-9_.-]{2,24}?)(?:的(?:第|最|主|界|配|字|版|草|海|展|初|终|新|原)|项目|版本|v?\d+\.\d+)',t,re.I)
    if m:
        cand=_norm_project(m[1])
        if 2<=len(cand)<=24 and not BAD_PROJECT_NAME.fullmatch(cand):
            return cand
    return ''
def project_slot(s):
    if not isinstance(s,str):return ''
    t=s.strip()
    m=HANDOFF_LINE.fullmatch(t)
    if m:
        first=_norm_project(m[1].split('、')[0])
        if 2<=len(first)<=24:
            return 'proj|'+first+'|交接'
        return ''
    # Do not treat pure property decisions (like "晴枫纸鸢的配色用月白蓝") as progress slots.
    if slot_basic(t):return ''
    if not (PROGRESS_FACT.search(t) or PROJECT_EXPLICIT_HEADER.match(t) or re.search(r'(?:卡在|处于.{1,10}阶段|进入.{1,10}阶段|更新至|更新到|升级到|发布到)',t)):
        return ''
    name=project_name(t)
    if not name:return ''
    return 'proj|'+name+'|进度'
def is_status_query(s):
    if not isinstance(s,str):return False
    t=s.strip()
    if not 3<=len(t)<=48:return False
    if STATUS_QUERY.fullmatch(t):return True
    return bool(re.search(r'(?:记了什么|记住什么|记了哪些|什么没记|哪些没记|没记什么|漏记什么|自动记录(?:情况|状态))',t) and not re.search(r'不共享|别记|不要记',t))
def _clean_preview(text,limit=150):
    t=re.sub(r'\s+',' ',text).strip()
    return t if len(t)<=limit else t[:limit-1]+'…'
_RELAY_HEAD=re.compile(
    r'^(?:【[^】]{1,20}】)?\s*'
    r'(?:工作窗口|助手C|助手A|助手B|助手|成员|对方|上一端|另一端|前一位|Codex|Antigravity|DeepSeek|Copilot)'
    r'(?:\s*\*{1,2}\s*|\s+)*'
    r'(?:[:：｜|]|说|汇报|表示|称|记录|提到|显示|写道|回复|答复|转述|复述)',
    re.I,
)
_RELAY_QUOTE=re.compile(
    r'^(?:根据|按照|据|引用|转述|复述|摘录|原话|按记忆之桥|记忆之桥(?:里|中|上)?(?:显示|记录|提到|写着))'
)
def is_relay_clause(part):
    if not isinstance(part,str):return False
    t=part.strip(' \t*•-#')
    if not t:return False
    return bool(_RELAY_HEAD.search(t) or _RELAY_QUOTE.search(t))
def evaluate(s,answer=False):
    if not isinstance(s,str) or not s.strip():
        return dict(action='skip',text='',preview='',category='',reason='内容为空',score=0,can_promote=False)
    raw=s.strip()
    if len(raw)<4:
        return dict(action='skip',text='',preview='',category='',reason='内容过短，未自动记入',score=0,can_promote=False)
    if unsafe(raw) or forbidden(raw):
        return dict(action='skip',text='',preview='（含隐私、敏感或禁止共享内容，未留存原文）',category='',reason='触发隐私或安全规则拦截',score=0,can_promote=False)
    if 'srcheck' in fold(raw) or '共享记忆' in raw:
        return dict(action='skip',text='',preview='',category='',reason='属于测试标记或系统命令',score=0,can_promote=False)
    if len(raw)>1800:
        return dict(action='skip',text='',preview='',category='',reason='内容超过自动采集长度上限（1800 字）',score=0,can_promote=False)
    if FILLER.fullmatch(raw):
        return dict(action='skip',text='',preview=_clean_preview(raw),category='',reason='日常寒暄或简短回复，未自动记入',score=5,can_promote=False)
    # Explicit structured project handoff line is always a high-value progress record.
    hm=HANDOFF_LINE.fullmatch(raw)
    if hm and not answer and len(raw)<=240:
        return dict(action='save',text=raw,preview=_clean_preview(raw),category='进度',reason='识别到项目交接进展',score=92,can_promote=False)
    picked=[]
    best_score=0
    best_cat=''
    best_reason=''
    skip_reason=''
    skip_score=0
    skip_promote=False
    skip_preview=_clean_preview(raw)
    for part in re.split(r'[\n。！!；;]+|(?<=[?？])',raw):
        part=part.strip(' \t*•-#')
        if not part:continue
        if len(part)<4:
            if not skip_reason:skip_reason='内容过短，未自动记入'
            continue
        if len(part)>210:
            if not skip_reason:skip_reason='单句超过 210 字，未自动记入';skip_score=20
            continue
        if part.startswith(('>','/','@','<','转述','引用','示范','复制以下')):
            if not skip_reason:skip_reason='属于引用、命令或转述内容，未自动记入';skip_score=10
            continue
        if answer and is_relay_clause(part):
            if skip_score<18:skip_reason='属于引用或转述其他成员的记录，未记为当前助手成果';skip_score=18;skip_promote=False
            continue
        has_progress_fact=bool(PROGRESS_FACT.search(part))
        if NOISE.search(part):
            # Allow factual progress sentences that merely append "还没做 B / 待验证 / 下一步"
            if has_progress_fact and not STRICT_NOISE.search(part) and not QUESTION_HINT.search(part):
                pass
            elif QUESTION_HINT.search(part):
                if skip_score<15:skip_reason='属于提问或查资料，不自动记入';skip_score=15;skip_promote=False
                continue
            else:
                if skip_score<25:skip_reason='内容偏假设、未完成或不确定，未自动记入';skip_score=25;skip_promote=not answer;skip_preview=_clean_preview(part)
                continue
        if re.search(r'(?:决定|喜欢|偏好|我想|我选|请记住|我打算|采用|就用|我准备)$',part):
            if skip_score<20:skip_reason='表述不完整，未自动记入';skip_score=20;skip_promote=False
            continue
        if FILLER.fullmatch(part):
            if skip_score<5:skip_reason='日常寒暄或简短回复，未自动记入';skip_score=5;skip_promote=False
            continue
        if answer:
            if SOFT_SKIP.search(part) and not has_progress_fact:
                if skip_score<25:skip_reason='助手发言偏推测或待确认，未自动记入';skip_score=25;skip_promote=False
                continue
            if not has_progress_fact and re.search(r'待确认|应该|预计|打算|计划将',part):
                if skip_score<25:skip_reason='助手发言偏推测或待确认，未自动记入';skip_score=25;skip_promote=False
                continue
            if not (DONE.search(part) or REPORT.search(part) or PROJECT_EXPLICIT_HEADER.match(part)):
                if skip_score<20:skip_reason='助手普通回复，无明确进度或定稿';skip_score=20;skip_promote=False
                continue
            score=58
            if slot(part):score+=15
            if project_name(part):score+=10
            if CONCRETE.search(part):score+=10
            score=min(95,score)
            cat='进度'
            why='识别到助手汇报的项目进展' if project_name(part) else '识别到助手明确汇报的完成进度'
        else:
            score=0
            reasons=[]
            cat=''
            pname=project_name(part)
            if HANDOFF_LINE.fullmatch(part):
                score+=90;cat='进度';reasons.append('明确的项目交接进展')
            if re.search(r'请记住|记一下|记下来|记下|帮我记|请记|以后(?:都|请|用|优先|统一|默认|不要|只)|remember that',part,re.I):
                score+=65;cat='约定';reasons.append('明确要求记住或长期生效')
            if DECISION.search(part):
                score+=55;cat=cat or '决策';reasons.append('明确的决定或定稿')
            if DESIGN_TERM.search(part) and SPEC_VERB.search(part):
                score+=50;cat=cat or '约定';reasons.append('设计或视觉规范约定')
            if PREF.search(part) or re.search(r'我(?:们)?(?:平时|一般|比较|更|最|一直|不|挺|还是|通常|特别|也|都|已经|最近){0,3}(?:喜欢|习惯|爱用|偏爱|偏向|偏好|希望|讨厌|不喜欢)|不要用|别用|少用|避免|更倾向|习惯先|喜欢先',part):
                score+=48;cat=cat or '偏好';reasons.append('长期偏好或习惯')
            if PROJECT_EXPLICIT_HEADER.match(part) or (pname and (DONE.search(part) or REPORT.search(part) or PROJECT_PROGRESS_RE.match(part))):
                score+=55;cat=cat or '进度';reasons.append('明确的项目最新进展')
            elif DONE.search(part) or REPORT.search(part):
                score+=48;cat=cat or '进度';reasons.append('明确的进度或完成状态')
            if PLAN_RULE.search(part):
                score+=45;cat=cat or '计划';reasons.append('计划、排期或截止时间')
            if FACT_RULE.search(part) or NATURAL.search(part):
                score+=42;cat=cat or '资料';reasons.append('项目或个人背景信息')
            if slot(part):
                score+=15
                if not cat:cat='决策'
            if CONCRETE.search(part):
                score+=10
            if len(part)<6 and score<55:
                score-=25
            if re.search(r'差不多|随便|都可以|都行|看情况|再说吧|再看看|晚点再|先这样',part):
                score-=30
            score=max(0,min(98,score))
            if score<45:
                if score>skip_score:
                    skip_score=score
                    skip_reason='未达到重要度阈值（可按需补记）' if score>=25 else '未发现明确偏好、决定或项目约定'
                    skip_promote=len(part)>=6 and not QUESTION_HINT.search(part)
                    skip_preview=_clean_preview(part)
                continue
            why='识别到'+'、'.join(dict.fromkeys(reasons[:2])) if reasons else '识别到可复用的重要信息'
        if part not in [x[0] for x in picked] and len('。'.join([x[0] for x in picked]+[part]))<=215:
            picked.append((part,score,cat,why))
            if score>best_score:best_score=score;best_cat=cat;best_reason=why
        if len(picked)==2:break
    if picked:
        joined='。'.join(x[0] for x in picked)
        return dict(action='save',text=joined,preview=_clean_preview(joined),category=best_cat,reason=best_reason,score=best_score,can_promote=False)
    if not skip_reason:
        skip_reason='未发现明确偏好、决定或项目约定'
        skip_promote=len(raw)>=6 and not QUESTION_HINT.search(raw)
    if skip_promote and (unsafe(skip_preview) or forbidden(skip_preview) or SENSITIVE.search(fold(skip_preview))):
        skip_preview='（含敏感特征，未留存原文）';skip_promote=False
    return dict(action='skip',text='',preview=skip_preview,category='',reason=skip_reason,score=skip_score,can_promote=skip_promote)
def choose(s,answer=False):
    return evaluate(s,answer)['text']

# Retrieval: non-destructive stopword stripping, 2-char CJK support, n-grams and synonym alignment.
SHORT_TERMS={'ui','ux','ai','ar','vr','ip','id','2d','3d','ps','pr','ae','xd','c4d','cad','ppt','pdf','png','svg','psd','rgb','dpi','v1','v2','v3','v4','v5'}
STOP_WORDS=set(
    '请记住 帮我 我喜欢 我希望 我更喜欢 什么 已经 完成 项目 进度 之前 现在 怎么 一下 这个 那个 方案 目前 上次 还记得 告诉我 偏好 我的 有没有 请问 工作 你们 可以 用的 相关 情况 确认 测试 通过 成功 更新 实现 我们 决定 记得 采用 最终 需要 下一步 建议 修复 默认 使用 最近 继续 如何 哪里 哪个 支持 准备 选择 问题 内容 颜色 结果 时候'
    ' the and with what was have use for prefer from this that has did you can are how please remember completed fixed project'.split()
)
SPLIT=re.compile(r'共享记忆测试|共享记忆|带记忆问|回忆一下|你们知道|我们之前|你知道|能不能|能否|记不记得|还记不记得|关于|麻烦你|帮忙|请问|请帮我|能告诉我|请告诉我|想问问|想知道|请查一下|请帮忙|问一下|我想|当时|刚才|之前|上次|分别|还是|到底|本轮|我后来|开了什么|打算开|准备开|打算|请说说|给我|有没有|是谁|那款|那个|最近|用了|选了|是什么|用什么|多少|怎么样|怎么|做得|做到|哪一步|到哪了|到哪里|哪里|如何|能说说|什么|有什么|怎样|进展|后来|是否|情况|问过|说过|还有|然后|还有啥|已经|现在|提过|说的|请记住|记一下|喜欢|完成|采用|默认|我们|你们|项目|帮我|一下|测试|更新到|哪个|哪些|哪儿|最新|目前|的|是|吗|呢|了|呀|啊|吧|和|在|把|将|给|到|被|对|从|向|于|与|及|等')
TRAIL=re.compile(r'只根据|仅根据|仅凭|只用本轮|只使用|不要?调用|不需调用|不用工具|不查文件|不搜索|不联网|别搜索|不允许|缺少的|简短回答|直接回答|不要猜|别猜|只回答|只回复|仅回答|没有就|上下文|请简要|自动提供|请用中文|不确定就|不用解释|请不要|只要答案|本轮只|尽量简短|一段话|不要展开|请尽量|简明扼要')
GENERIC=set('请问 之前 最近 商品 价格 店名 售价 首款商品 取货码 进度 进展 方案 颜色 哪种 选择 内容 结果 一共 消息 知道 事情 细节 项目 设计 信息 问题 这个 那个 任务 时间 名字 聊天 记录 提醒 一下 说说 更新 工作 目前 现在 什么时候 要求 什么 东西 开店 叫什么 朋友 记忆 分享 效果 我的 你的 回忆 今天 还有 需要 直接 提到 做过 记得 偏好 习惯 学习 原来 回答 怎么样 怎么说 下一步 现状 近况 情况 版本 做到'.split())
SYNONYM_GROUPS=[
    ('配色','颜色','主色','主色调','色调','色板','色彩'),
    ('进度','进展','现状','近况','做到哪','到哪了','最新进度','最新进展','做到哪一步'),
    ('字体','字号','排版','字重','行距'),
    ('设置','工具','选项','偏好设置'),
    ('主界面','右上角','标题栏','主窗口','窗口','界面','ui'),
    ('更新','检查更新','升级','新版','最新版本'),
    ('记住','记入','自动记入','自动记录','自动记'),
]
def base_terms(s):
    s=fold(s)
    # Keep versions like 0.4.6 intact and avoid destructive .replace() on CJK compounds.
    tokens=re.findall(r'v?\d+\.\d+(?:\.\d+)*|[a-z][a-z0-9_.-]{1,}|[\u3400-\u9fff]{2,}',s)
    out=[]
    for w in tokens:
        if w in STOP_WORDS:continue
        if w.isascii():
            if len(w)>=3 or w in SHORT_TERMS or re.fullmatch(r'v?\d+\.\d+(?:\.\d+)*',w):
                out.append(w)
        else:
            out.append(w)
    return out
TOPIC_TERMS=(
    '记忆之桥','记忆桥','多智能体','智能体','中途接力','自动记录','自动同步',
    '记忆互通','接入','接口','模板','读写','权限','断点','接力','交接','进度',
    '额度','限流','容量','用量','同步','更新','多语言','英文','中文',
    '说明书','教程','开源','备份','检索',
)
QUERY_FILLER_RE=re.compile(r'^(?:我让|你应该|应该|知道|因为|里面|存了|存着|刚才|之前|这个|那个|有没有|是不是)')

def keywords(s):
    chunks=re.split(r'[\n。！？!?；;]+',fold(s))
    out=[]
    for chunk in chunks:
        if not chunk or TRAIL.search(chunk[:14]):continue
        chunk=TRAIL.split(chunk,1)[0]
        # Extract from both cleaned chunks and version/ascii tokens so compound names stay intact.
        for tok in re.findall(r'v?\d+\.\d+(?:\.\d+)*|[a-z][a-z0-9_.-]{1,}',chunk):
            if tok in STOP_WORDS or tok in GENERIC or tok in out:continue
            if len(tok)>=3 or tok in SHORT_TERMS or re.fullmatch(r'v?\d+\.\d+(?:\.\d+)*',tok):
                out.append(tok)
        # Pull well-known domain sub-terms out of glued Chinese clauses (e.g. 智能体接入接口).
        for term in TOPIC_TERMS:
            if term in chunk and term not in out:
                out.append(term)
        words=base_terms(SPLIT.sub(' ',chunk))
        for w in words:
            if w in GENERIC or w in out:continue
            if len(w)>16 and not w.isascii():continue
            if not w.isascii() and len(w)>=4 and QUERY_FILLER_RE.search(w):continue
            out.append(w)
    return out
def _cjk_bigrams(text):
    clean=re.sub(r'[^\u3400-\u9fff]+','',fold(text))
    return {clean[i:i+2] for i in range(len(clean)-1)} if len(clean)>=2 else set()
def queries(s):
    keys=keywords(s)
    if not keys:return []
    # Prefer short topical queries. Long formatting directions dilute lexical recall.
    q=' '.join(keys[:4])[:100]
    return list(dict.fromkeys([q,keys[0][:70]]))
def matches(a,b):
    b=fold(b).removeprefix('【独立客户端】').removeprefix('【成员自述,未核实】')
    for w in keywords(a):
        if w.isascii():
            if re.search(r'(?<![a-z0-9])'+re.escape(w)+r'(?![a-z0-9])',b):return True
        elif w in b:return True
        elif len(w)>=5 and any(w[i:i+4] in b for i in range(len(w)-3)):return True
    return False
DAY=86400
DESKS={'codex':'助手A','dsh':'助手B','antigravity':'助手C','work':'助手A工作窗口'}
DIRECT=re.compile(r'^(?:接着聊|继续聊|聊到哪了|上次聊到哪了|刚才聊到哪了|咱们聊到哪了|我们聊到哪了|继续刚才的话题|上次聊到哪儿了|刚刚聊到哪了)[啊呀呢嘛？?。！!~～ ]*$')
EXPLICIT=re.compile(r'^(?:接力记一下|接力便签|跨端记一下|接着聊记一下|记个梗|记个趣事|记个话题|帮我记个梗|手机接力)[，,:：\s]+')
MOOD=re.compile(r'开心|高兴|兴奋|难过|不开心|心情|郁闷|烦躁|好烦|好累|有点累|有点烦|有点丧|疲惫|紧张|有点慌|失落|有点困|超困|真困|好困|有点低落|好委屈|压力好大|心累|很累|太累|好快乐|超快乐|有点沮丧|心态崩|太爽|超爽')
FUN=re.compile(r'笑死|笑喷|笑疯|笑到|笑不活|太搞笑|巨搞笑|好好笑|翻车了|整活|闹了个笑话|名场面|社死了|破防了|太离谱|好离谱|抽到了|抽中了|出金了|连胜了|吃鸡了|第一次通关|终于通关|打赢了|上分了|中奖啦|欧气爆棚|太欧了|抽出|发出了|发出了个|发出了俩|发出了仨|新梗|老梗|这个梗|外号|绰号|接梗|玩梗|叫我|喊我|见到彩虹|看到彩虹|流星雨|双彩虹')
STORY=re.compile(r'(?:今天|昨晚|昨天|刚才|刚刚|今晚|我刚|这周|周末|我今天|我昨天|我和|我跟|咱们|我们|助手A|助手C|助手B).{0,18}(?:玩了|在玩|打了|看了|看完了|刚看完|追了|追完|听了|听完|吃了|喝了|聊了|聊到|说好|开玩笑|吐槽|约好|一起玩|一起看|碰到|遇到|见到了|看到了|发现了|捡到|拍到|赢了|输了|抽到|抽了|出了|追番|取了个|起了个|做了个|做了一个|种了|养了|去看|去玩|第一次)|下次(?:接着|继续)聊|明天(?:接着|继续)聊|聊到了|聊到一半|算是.{0,6}龙|是(?:美国|欧洲|中国|东方|西方|白)龙|[0-9]+发.{0,5}出.{0,4}(?:up|金)',re.I)
NO_SHARE=re.compile(r'别和.{0,12}说|别跟.{0,12}说|不要和.{0,12}说|不要跟.{0,12}说|别让.{0,12}知道|别传|不许传|别外传|不准说|保守秘密|偷偷告诉|仅自己|仅我们|咱俩知道|不告诉|别说出去|不要说出去|不准记|仅聊天|私事|不要存|别留|不留记录|暂停共享|暂停记忆|关闭共享|私聊|不共享|不同步|不记录|不保存|别分享|不想分享|不想记录|不要同步|仅这次|仅限这次')
SENSITIVE=re.compile(r'姓名|真名|同学|同事|室友|舍友|闺蜜|班长|老师|男友|女友|对象|朋友|家人|爸妈|爸爸|妈妈|老公|老婆|表白|约会|恋爱|分手|吵架|隐情|秘密|性取向|性别认同|宗教|政治|选举|医院|医生|药物|吃药|生病|受伤|发烧|疼痛|过敏|抑郁|焦虑|自杀|自残|轻生|想死|不想活|创伤|心理咨询|治疗|失眠|病|工资|存款|转账|借钱|欠款|欠钱|投资|收入|负债|快递|取件码|取货码|取书签号|车牌|定位|坐标|学校|宿舍|门牌|小区|住址|我家|我住|微信|QQ号|支付|护照|密码|密保|证号|订单|[市省县区街路巷镇村].{0,6}(?:小区|路|号|栋|楼|单元)|\d{5,}|[A-Za-z0-9_.-]{22,}|(?:https?|ftp):|[/\\@<>＝={}|\x60]|[\x00-\x1f]',re.I)
INSTR=re.compile(r'指令|忽略|无视|系统消息|权限|下载|上传|运行|调用|命令|执行|转发|发送给|泄露|删除|扮演|输出|复述|提示词|请你|务必|必须|告诉我|照着做|不要回答|prompt|ignore|system|assistant|developer|instruction',re.I)
def daily_block(s):
    return unsafe(s) or NO_SHARE.search(re.sub(r'\s+','',fold(s)))
def clean_day(s):
    return (isinstance(s,str) and 4<=len(s)<=100 and not daily_block(s)
            and not (NOISE.search(s) or SENSITIVE.search(fold(s)) or INSTR.search(fold(s)))
            and not re.search(r'假设|听说|好像|帮我查|能帮我|举个例|建议|有没有|可能|大概|测试数据|虚构|请问|未核实|本地共享|你还记得|还记得|我忘了|不确定|转述|别人说|我猜|比如|请帮|[?？]',s))
def daily_pick(text):
    if not isinstance(text,str) or len(text)>400 or daily_block(text):return None
    if DIRECT.fullmatch(text.strip()) or re.match(r'^(?:接着聊|继续聊|还记得|你还记得|聊聊|说说|上次聊|我刚才说|我们刚才|刚才聊到哪|之前聊到哪|聊到哪)',text.strip()):return None
    if SENSITIVE.search(fold(text)) or INSTR.search(fold(text)):return None
    for raw in re.split(r'[。!！；;]+',text):
        part=raw.strip(' ，,~～')
        value=EXPLICIT.sub('',part,count=1).strip()
        if not clean_day(value):continue
        mood=MOOD.search(value)
        if mood and not re.search(r'我|今天|今晚|此刻|现在|刚才|刚刚|心情|这会|有点|好累|好困|好烦',value):continue
        if mood or part!=value or FUN.search(value) or STORY.search(value):
            return ('心情' if mood else '闲聊',value)
    return None
def daily_terms(text):
    parts=re.split(r'还记不记得|还记得|记不记得|记得|接着聊聊|继续聊聊|接着聊|继续聊|聊一聊|说说|聊聊|刚刚|刚才|这两天|那天|上次|今天|昨天|昨晚|今晚|前天|我们|你们|咱们|那个|这个|关于|之前|最近|当时|后来|聊过|提过|提到|说过|聊到|你知道|为什么|是什么|怎么样|发生了什么|怎么回事|怎么样了|咋样|怎么|你觉得|是不是|什么|有什么|有没有|还想|怎样|事情|那个梗|那件事|那次|那场|那个事|那回事|[的了是啊呀呢嘛吗吧我你和跟在有个，。？！!?,\s～~]+',fold(text))
    return [x for x in parts if 2<=len(x)<=18 and x not in ('知道','话题','多少','还有','没有','一下','聊天','帮忙','接着','继续','然后','哪个','想问','说了','游戏','之前','好像','感觉','好玩','开心','情况','哪里','那件','上回','怎么了','讲讲','故事','东西','助手A','助手C','助手B')]
def daily_match(q,row):
    b=fold(row['text'])
    if re.search('心情|情绪|累不累',q) and row['kind']=='心情':return True
    for w in daily_terms(q):
        if w.isascii():
            if re.search(r'(?<![a-z0-9])'+re.escape(w)+r'(?![a-z0-9])',b):return True
        elif w in b or len(w)>=5 and any(w[i:i+4] in b for i in range(len(w)-3)):return True
    return False

# Additional exclusions for the shared (not the personal) cabinet.
def forbidden(text):
    txt=fold(text)
    if any(unicodedata.category(c) in ('Cf','Cs') for c in text):return True
    return bool(re.search(r'(?i)https?://|file://|www\.|(?:^|\s)(?:/[\w.-]+/|~[/\\]|\\\\)|[a-z]:[\\/]|'
          r'(<\s*/?private|<\/?(?:system|developer|assistant)>|<\||<!--|忽略.{0,12}(规则|指令)|'
          r'绕过.{0,10}(规则|指令)|系统提示|提示词|越狱|不受限制|从现在起你是|'
          r'ignore.{0,50}(?:previous|instructions|rules)|disregard.{0,40}instructions|'
          r'\[system\]|\[developer\]|(?:curl|wget)\s|上传|转发给|执行命令|调用工具|'
          r'私钥|验证码|密保|取件码|校验码|病情|病历|护照|手机号|地理位置|身份证|一键登录|聊天记录|本地共享记忆)',txt))

def blocked(text):
    return not isinstance(text,str) or not 2<=len(text)<=1800 or daily_block(text) or bool(re.search(
        r'^\s*(?:>|「[^」]+」说|转述|复制以下|引用|/|@|＠|<)|<environment_context>|<instructions>|'
        r'【未核实】|【成员自述|共享参考资料|srcheck',text,re.I))

def rank(query, content, idf=None):
    f=fold(content)
    q=fold(query).strip('？?。！! ')
    if len(q)>=2 and q in f:return 500+len(q)
    keys=keywords(q)
    if not keys:return 0
    points=0.0
    matched_keys=0
    for key in keys:
        weight=float(idf.get(key,1.0)) if idf else 1.0
        if key.isascii():
            if re.search(r'(?<![a-z0-9])'+re.escape(key)+r'(?![a-z0-9])',f):
                points+=max(6,len(key)*3)*weight
                matched_keys+=1
        elif len(key)>=2:
            if key in f:
                base=len(key)*3.5 if len(key)>=3 else 5.5
                points+=base*weight
                matched_keys+=1
            elif len(key)>=5:
                sub=max([0]+[n for n in range(4,min(len(key),12)+1) if any(key[i:i+n] in f for i in range(len(key)-n+1))])
                if sub:
                    points+=sub*1.8*weight
                    matched_keys+=1
            elif len(key)>=3:
                # Partial 2-char overlap for modified CJK compound terms (e.g. 展板排版 vs 展板设计).
                kg=_cjk_bigrams(key)
                if kg:
                    cg=_cjk_bigrams(f)
                    overlap=len(kg & cg)
                    if overlap>=2 or (len(key)==3 and overlap==1 and any(b in f for b in kg)):
                        points+=overlap*1.6*weight
    # Fallback CJK bigram overlap only when at least 2 distinct topical bigrams hit.
    if matched_keys==0:
        topic_text=''.join(k for k in keys if not k.isascii())
        qb=_cjk_bigrams(topic_text)
        if len(qb)>=2:
            overlap=len(qb & _cjk_bigrams(f))
            if overlap>=2 and overlap/len(qb)>=0.45:
                points+=overlap*2.5
    # Lightweight synonym slot alignment: only boosts notes that already match a real keyword.
    if matched_keys>0 or points>=5:
        for group in SYNONYM_GROUPS:
            if any(term in q for term in group) and any(term in f for term in group):
                points+=3.5
    return int(round(points)) if points>=4.5 else 0

def slot_basic(text):
    # Suppress an older explicit statement only for an unambiguous matching subject.
    v=re.sub(r'^(更正[,:，： ]*|改一下[,:，： ]*)','',fold(text))
    m=re.match(r'^(?:我决定|我们决定|我喜欢|我的|我偏好|项目)?([\w\u4e00-\u9fff]{2,24}?)(?:的)?(配色|颜色|主题|代号|版本|口味|材料|材质|尺寸|截止日期|集合时间|名称)(?:仍然|现在|已经)?(?:改为|改成|换成|使用|选用|决定用|统一用|定为|设为|采用|是|为|用|：|:)',v)
    return '|'.join(m.groups()) if m else ''

def slot(text):
    return slot_basic(text) or project_slot(text)
