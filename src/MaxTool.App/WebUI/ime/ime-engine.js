/*!
 * MaxTool Dual-Mode IME Prototype Engine (原创轻量中文输入引擎，零外部依赖)
 * Supports:
 *   - 9-key (T9) Pinyin segmentation, left syllable lock & progressive commit
 *   - 26-key full Pinyin, manual apostrophe split & initials (简拼)
 *   - Phrase prediction (联想词) & localStorage dynamic frequency tuning
 */
(function (root, factory) {
  if (typeof module === 'object' && module.exports) {
    module.exports = factory();
  } else {
    root.MaxToolImeEngine = factory();
  }
})(typeof self !== 'undefined' ? self : this, function () {
  'use strict';

  var STORAGE_KEY = 'maxtool_ime_proto_freq_v1';

  var DIGIT_LETTERS = {
    '2': 'abc', '3': 'def', '4': 'ghi', '5': 'jkl',
    '6': 'mno', '7': 'pqrs', '8': 'tuv', '9': 'wxyz'
  };

  var CHAR_TO_DIGIT = {};
  Object.keys(DIGIT_LETTERS).forEach(function (d) {
    var letters = DIGIT_LETTERS[d];
    for (var i = 0; i < letters.length; i++) {
      CHAR_TO_DIGIT[letters[i]] = d;
    }
  });

  function toDigits(pinyin) {
    var out = '';
    for (var i = 0; i < pinyin.length; i++) {
      var ch = pinyin[i].toLowerCase();
      if (CHAR_TO_DIGIT[ch]) out += CHAR_TO_DIGIT[ch];
    }
    return out;
  }

  // 高频音节 -> 常用字（按使用频率降序排列）
  var RAW_SYLLABLES = {
    a: '啊阿呵嗄腌',
    ai: '爱哎唉矮挨癌艾碍',
    an: '安按案暗岸俺氨鞍',
    ang: '昂盎肮',
    ao: '奥傲熬澳凹袄',
    ba: '吧把八爸拔霸罢巴疤扒',
    bai: '白百败摆拜柏掰',
    ban: '半办班版般板搬伴拌瓣',
    bang: '帮棒榜绑邦旁镑',
    bao: '包报保爆抱宝饱暴薄堡',
    bei: '被北背倍备杯悲碑卑辈',
    ben: '本奔笨苯',
    beng: '崩蹦泵绷',
    bi: '比笔必币壁避鼻闭逼毕秘',
    bian: '变边便编扁辨遍鞭',
    biao: '表标飙彪镖',
    bie: '别憋瘪蹩',
    bin: '宾滨彬斌鬓',
    bing: '并病兵冰饼柄丙',
    bo: '波播博伯脖薄驳玻搏',
    bu: '不步部补布捕卜堡',
    ca: '擦嚓',
    cai: '才菜猜采财彩踩裁',
    can: '参残餐惨灿蚕',
    cang: '藏仓苍沧',
    cao: '草操曹槽糙',
    ce: '测策册侧厕',
    cen: '岑参',
    ceng: '曾层蹭',
    cha: '差查插茶察叉刹',
    chai: '拆差柴',
    chan: '产单颤馋禅缠铲',
    chang: '长常场唱厂尝肠昌偿',
    chao: '超朝炒吵潮抄巢',
    che: '车撤彻扯澈',
    chen: '沉陈晨趁臣尘衬',
    cheng: '成程城称乘承撑诚橙',
    chi: '吃持迟尺齿赤池翅痴',
    chong: '冲重充虫崇宠',
    chou: '抽仇丑愁臭筹酬',
    chu: '出除处初楚储触厨础',
    chuan: '传穿船川串喘',
    chuang: '窗床创闯',
    chui: '吹垂锤',
    chun: '春纯蠢唇醇',
    chuo: '戳绰',
    ci: '次词此刺磁辞慈瓷',
    cong: '从聪匆丛',
    cou: '凑',
    cu: '粗促醋簇',
    cuan: '窜攒',
    cui: '催脆翠摧',
    cun: '村存寸',
    cuo: '错措搓挫',
    da: '大打达答搭哒',
    dai: '带待代袋呆戴贷歹',
    dan: '但单蛋担弹淡诞胆',
    dang: '当档党挡荡',
    dao: '到道倒刀导岛盗稻',
    de: '的得德',
    dei: '得',
    deng: '等灯登邓凳',
    di: '地第低底弟帝敌递滴',
    dian: '点电店典垫颠殿',
    diao: '掉调吊钓雕',
    die: '跌叠爹蝶碟',
    ding: '定顶丁订盯钉鼎',
    diu: '丢',
    dong: '动东懂冬洞冻董',
    dou: '都斗豆抖陡兜',
    du: '度读毒独肚堵赌渡',
    duan: '断段短端锻',
    dui: '对队堆兑',
    dun: '顿盾蹲敦炖',
    duo: '多躲夺朵堕',
    e: '饿额恶俄鹅哦',
    ei: '诶',
    en: '嗯恩',
    er: '而二儿尔耳',
    fa: '发法罚伐乏',
    fan: '反饭翻繁烦范犯凡返',
    fang: '放方房防访纺芳仿',
    fei: '非飞费肥废肺',
    fen: '分粉份纷奋愤',
    feng: '风封峰疯丰锋逢缝',
    fo: '佛',
    fou: '否',
    fu: '服副复负父付富福符附',
    ga: '嘎尬',
    gai: '该改盖概丐',
    gan: '干感敢赶甘肝杆',
    gang: '刚港钢岗杠纲',
    gao: '高搞告稿糕膏',
    ge: '个各歌哥格割革搁鸽',
    gei: '给',
    gen: '跟根',
    geng: '更耕梗',
    gong: '工公功共攻供宫弓贡',
    gou: '够构购狗沟钩',
    gu: '古故股顾估鼓骨固孤',
    gua: '挂瓜刮寡',
    guai: '怪乖拐',
    guan: '关管观官惯馆冠罐',
    guang: '光广逛',
    gui: '归贵鬼跪轨柜规',
    gun: '滚棍',
    guo: '过国果锅郭',
    ha: '哈哈哈',
    hai: '还海害孩',
    han: '汉含汗寒喊韩旱',
    hang: '行航',
    hao: '好号毫耗豪浩',
    he: '和喝合何核河盒荷',
    hei: '黑嘿',
    hen: '很恨狠痕',
    heng: '横恒衡哼',
    hong: '红轰宏洪虹',
    hou: '后候厚猴喉',
    hu: '乎护互户呼虎湖胡忽',
    hua: '话化花画划华滑',
    huai: '坏怀淮',
    huan: '还换环欢缓幻',
    huang: '黄慌皇晃荒谎',
    hui: '会回灰汇挥辉毁恢',
    hun: '混婚魂昏',
    huo: '或火活货伙获',
    ji: '几己及技机基记激集即级计击鸡季急寄',
    jia: '家加假价架甲夹驾佳',
    jian: '见间件建尖简检减肩健坚键',
    jiang: '将讲江降奖酱疆',
    jiao: '叫教交脚觉校较角焦胶',
    jie: '接结解姐界借街节截',
    jin: '进今金近紧仅尽筋禁',
    jing: '经精京景境镜静惊净竞',
    jiong: '窘',
    jiu: '就久九旧酒救究',
    ju: '局句据举具巨剧居聚拒',
    juan: '卷捐倦圈',
    jue: '觉决绝角掘',
    jun: '军均俊君菌',
    ka: '卡咖',
    kai: '开凯慨',
    kan: '看砍刊',
    kang: '抗康',
    kao: '靠考烤',
    ke: '可刻科客课克颗渴',
    ken: '肯啃',
    keng: '坑',
    kong: '空控恐孔',
    kou: '口扣抠',
    ku: '苦哭库酷裤',
    kua: '跨夸垮',
    kuai: '快块筷',
    kuan: '宽款',
    kuang: '况狂矿框',
    kui: '亏愧溃',
    kun: '困昆捆',
    kuo: '括扩阔',
    la: '啦拉辣蜡腊',
    lai: '来赖',
    lan: '蓝拦懒烂篮兰',
    lang: '浪狼朗郎',
    lao: '老劳捞牢',
    le: '了乐勒',
    lei: '类雷累泪',
    leng: '冷愣',
    li: '里力理离立利例礼丽历李',
    lia: '俩',
    lian: '连脸练联恋怜炼',
    liang: '两亮量粮凉良谅',
    liao: '聊了料疗',
    lie: '列烈裂猎',
    lin: '林临淋邻',
    ling: '另领零灵令铃',
    liu: '流留六刘柳',
    long: '龙拢笼聋隆',
    lou: '楼漏露',
    lu: '路录鲁陆炉鹿露',
    luan: '乱卵',
    lue: '略',
    lun: '论轮',
    luo: '落罗螺逻',
    lv: '律绿率旅虑',
    ma: '吗妈马麻码骂嘛',
    mai: '买卖麦脉迈',
    man: '满慢漫蛮曼',
    mang: '忙盲茫',
    mao: '毛猫冒贸帽矛',
    me: '么嘛',
    mei: '没每美眉妹煤枚',
    men: '们门闷',
    meng: '梦猛萌蒙',
    mi: '米密迷秘蜜',
    mian: '面免棉眠',
    miao: '秒妙描庙苗',
    mie: '灭',
    min: '民敏',
    ming: '明名命鸣',
    mo: '模魔末莫摸默磨',
    mou: '某谋',
    mu: '目木母幕墓牧',
    na: '那哪拿纳',
    nai: '奶耐奈',
    nan: '难南男',
    nang: '囊',
    nao: '脑闹恼',
    ne: '呢哪',
    nei: '内那哪',
    nen: '嫩',
    neng: '能',
    ni: '你拟尼泥',
    nian: '年念',
    niang: '娘酿',
    niao: '鸟尿',
    nie: '捏',
    nin: '您',
    ning: '宁凝',
    niu: '牛扭纽',
    nong: '弄浓农',
    nu: '努怒',
    nuan: '暖',
    nue: '虐',
    nuo: '诺挪',
    nv: '女',
    o: '哦喔噢',
    ou: '欧偶呕',
    pa: '怕爬趴',
    pai: '排拍派牌',
    pan: '盘判盼攀',
    pang: '旁胖',
    pao: '跑炮泡抛',
    pei: '配陪赔佩',
    pen: '喷盆',
    peng: '碰朋棚',
    pi: '皮批匹疲劈',
    pian: '片篇偏骗',
    piao: '票飘漂',
    pie: '撇',
    pin: '品拼频贫',
    ping: '平屏评瓶凭',
    po: '破坡迫婆',
    pou: '剖',
    pu: '普扑铺谱',
    qi: '起气其七期奇汽器企齐骑弃妻棋欺启',
    qia: '卡掐',
    qian: '前钱千签欠浅迁',
    qiang: '强抢墙枪',
    qiao: '桥敲巧悄',
    qie: '切且',
    qin: '亲琴侵勤',
    qing: '请清轻情青庆晴倾',
    qiong: '穷',
    qiu: '求球秋',
    qu: '去区取趣曲',
    quan: '全权圈劝泉',
    que: '确却缺',
    qun: '群裙',
    ran: '然染燃',
    rang: '让',
    rao: '绕扰',
    re: '热惹',
    ren: '人任认忍',
    reng: '仍扔',
    ri: '日',
    rong: '容融荣',
    rou: '肉柔',
    ru: '如入',
    ruan: '软',
    rui: '瑞锐',
    run: '润',
    ruo: '若弱',
    sa: '撒洒',
    sai: '赛塞',
    san: '三散伞',
    sang: '桑丧',
    sao: '扫骚',
    se: '色涩',
    sen: '森',
    seng: '僧',
    sha: '杀沙傻',
    shai: '晒筛',
    shan: '山闪善扇删',
    shang: '上商伤赏尚',
    shao: '少烧哨绍',
    she: '设社射舍舌蛇',
    shei: '谁',
    shen: '什深身神审伸',
    sheng: '生声省升胜剩',
    shi: '是时十使事市实识世式始适试示失势',
    shou: '手受收首守兽瘦',
    shu: '书数树输属术熟暑',
    shua: '刷耍',
    shuai: '帅甩摔',
    shuan: '拴',
    shuang: '双爽',
    shui: '水睡谁税',
    shun: '顺瞬',
    shuo: '说',
    si: '四死思似私司丝',
    song: '送松宋',
    sou: '搜',
    su: '诉素速俗苏',
    suan: '算酸',
    sui: '岁随虽碎',
    sun: '损孙',
    suo: '所缩锁',
    ta: '他她它塔踏',
    tai: '太台态抬',
    tan: '谈弹坦叹',
    tang: '汤糖躺唐',
    tao: '套逃掏讨',
    te: '特',
    teng: '疼腾',
    ti: '体提题替踢',
    tian: '天田甜填',
    tiao: '条跳调挑',
    tie: '贴铁',
    ting: '听停厅挺',
    tong: '同通统痛童铜',
    tou: '头透偷投',
    tu: '图突土兔吐涂',
    tuan: '团',
    tui: '退推腿',
    tun: '吞',
    tuo: '拖脱托',
    wa: '哇挖瓦',
    wai: '外歪',
    wan: '完万晚玩碗',
    wang: '王网往忘望旺',
    wei: '为位微未威围尾维伟喂',
    wen: '文问稳温闻',
    weng: '翁',
    wo: '我握窝卧',
    wu: '无五物午屋务误乌武',
    xi: '西洗戏细息喜吸稀系习',
    xia: '下夏吓瞎虾',
    xian: '先现线显限险鲜咸嫌闲献县仙',
    xiang: '想向像香项响乡享',
    xiao: '小笑效消校晓销',
    xie: '写谢些鞋邪血',
    xin: '新心信欣辛',
    xing: '行性兴星形幸醒',
    xiong: '兄胸雄熊',
    xiu: '修休秀袖',
    xu: '需须许续虚序',
    xuan: '选旋宣悬',
    xue: '学血雪',
    xun: '训迅寻巡',
    ya: '呀压牙亚押',
    yan: '眼言演颜烟研延严',
    yang: '样阳洋养扬羊',
    yao: '要咬药摇邀腰',
    ye: '也夜业页野叶',
    yi: '一以已意议易衣移医亿艺异宜',
    yin: '因引音阴银',
    ying: '应影赢硬英迎营',
    yo: '哟',
    yong: '用永勇拥泳',
    you: '有又由游友优右油',
    yu: '与于语鱼雨育遇余予预欲',
    yuan: '元原远圆愿员院',
    yue: '月越约乐',
    yun: '云运允晕',
    za: '咱砸杂',
    zai: '在再灾载',
    zan: '咱赞',
    zang: '脏葬',
    zao: '早造操遭',
    ze: '则责择',
    zei: '贼',
    zen: '怎',
    zeng: '增',
    zha: '炸扎眨',
    zhai: '摘窄宅',
    zhan: '站战占展',
    zhang: '张长章涨掌账',
    zhao: '找着照招',
    zhe: '这着者遮',
    zhen: '真针阵震',
    zheng: '正整证争政挣',
    zhi: '之只知制至直治指质止志值',
    zhong: '中重种众终钟',
    zhou: '周州舟',
    zhu: '主住注助祝猪',
    zhua: '抓',
    zhuan: '转专赚',
    zhuang: '装状撞',
    zhui: '追坠',
    zhun: '准',
    zhuo: '桌抓',
    zi: '字自子紫资',
    zong: '总纵宗',
    zou: '走',
    zu: '组足族租',
    zuan: '钻',
    zui: '最嘴罪醉',
    zun: '尊',
    zuo: '做作坐左昨'
  };

  // 高频词组：[汉字词, 拼音(空格分隔), 权重]
  var RAW_WORDS = [
    // 日常高频
    ['你好', 'ni hao', 980],
    ['您好', 'nin hao', 620],
    ['我们', 'wo men', 990],
    ['你们', 'ni men', 940],
    ['他们', 'ta men', 930],
    ['她们', 'ta men', 700],
    ['它们', 'ta men', 650],
    ['今天', 'jin tian', 960],
    ['明天', 'ming tian', 920],
    ['昨天', 'zuo tian', 850],
    ['现在', 'xian zai', 960],
    ['晚上', 'wan shang', 880],
    ['早上', 'zao shang', 840],
    ['中午', 'zhong wu', 800],
    ['下午', 'xia wu', 820],
    ['时间', 'shi jian', 910],
    ['什么', 'shen me', 970],
    ['怎么', 'zen me', 950],
    ['为什么', 'wei shen me', 920],
    ['怎么样', 'zen me yang', 890],
    ['哪里', 'na li', 880],
    ['这里', 'zhe li', 890],
    ['那里', 'na li', 870],
    ['这个', 'zhe ge', 950],
    ['那个', 'na ge', 930],
    ['可以', 'ke yi', 960],
    ['不行', 'bu xing', 880],
    ['好的', 'hao de', 950],
    ['没关系', 'mei guan xi', 870],
    ['没事', 'mei shi', 900],
    ['谢谢', 'xie xie', 970],
    ['谢谢你', 'xie xie ni', 890],
    ['对不起', 'dui bu qi', 910],
    ['不好意思', 'bu hao yi si', 860],
    ['不客气', 'bu ke qi', 840],
    ['没有', 'mei you', 960],
    ['不是', 'bu shi', 950],
    ['就是', 'jiu shi', 930],
    ['还是', 'hai shi', 910],
    ['但是', 'dan shi', 910],
    ['因为', 'yin wei', 900],
    ['所以', 'suo yi', 900],
    ['虽然', 'sui ran', 840],
    ['如果', 'ru guo', 910],
    ['已经', 'yi jing', 920],
    ['正在', 'zheng zai', 880],
    ['需要', 'xu yao', 910],
    ['想要', 'xiang yao', 880],
    ['喜欢', 'xi huan', 920],
    ['知道', 'zhi dao', 950],
    ['觉得', 'jue de', 930],
    ['认为', 'ren wei', 830],
    ['应该', 'ying gai', 900],
    ['可能', 'ke neng', 910],
    ['一定', 'yi ding', 890],
    ['真的', 'zhen de', 910],
    ['当然', 'dang ran', 860],
    ['非常', 'fei chang', 880],
    ['特别', 'te bie', 870],
    ['比较', 'bi jiao', 880],
    ['问题', 'wen ti', 920],
    ['东西', 'dong xi', 900],
    ['地方', 'di fang', 880],
    ['时候', 'shi hou', 920],
    ['朋友', 'peng you', 900],
    ['大家', 'da jia', 910],
    ['家人', 'jia ren', 830],
    ['工作', 'gong zuo', 890],
    ['学习', 'xue xi', 880],
    ['休息', 'xiu xi', 860],
    ['睡觉', 'shui jiao', 890],
    ['吃饭', 'chi fan', 910],
    ['喝水', 'he shui', 840],
    ['出门', 'chu men', 820],
    ['回家', 'hui jia', 860],
    ['开始', 'kai shi', 910],
    ['结束', 'jie shu', 870],
    ['继续', 'ji xu', 860],
    ['准备', 'zhun bei', 900],
    ['完成', 'wan cheng', 870],
    ['解决', 'jie jue', 860],
    ['帮忙', 'bang mang', 890],
    ['帮我', 'bang wo', 880],
    ['方便', 'fang bian', 860],
    ['麻烦', 'ma fan', 850],
    ['注意', 'zhu yi', 870],
    ['安全', 'an quan', 850],
    ['开心', 'kai xin', 860],
    ['高兴', 'gao xing', 830],
    ['舒服', 'shu fu', 830],
    ['好看', 'hao kan', 850],
    ['好用', 'hao yong', 880],
    ['厉害', 'li hai', 880],
    ['明白', 'ming bai', 890],
    ['收到', 'shou dao', 910],
    ['稍等', 'shao deng', 870],
    ['等下', 'deng xia', 890],
    ['等一下', 'deng yi xia', 920],
    ['一会儿', 'yi hui er', 840],
    ['一会', 'yi hui', 850],
    ['再见', 'zai jian', 860],
    ['拜拜', 'bai bai', 850],
    ['晚安', 'wan an', 870],
    ['早安', 'zao an', 840],
    ['哈哈', 'ha ha', 900],
    ['哈哈哈', 'ha ha ha', 880],
    ['不过', 'bu guo', 860],
    ['或者', 'huo zhe', 840],
    ['而且', 'er qie', 850],
    ['一起', 'yi qi', 910],
    ['一直', 'yi zhi', 880],
    ['一样', 'yi yang', 890],
    ['一些', 'yi xie', 860],
    ['一下', 'yi xia', 920],
    ['一点', 'yi dian', 880],
    ['一次', 'yi ci', 850],
    ['所有', 'suo you', 850],
    ['全部', 'quan bu', 860],
    ['部分', 'bu fen', 820],
    ['发现', 'fa xian', 870],
    ['记得', 'ji de', 860],
    ['忘记', 'wang ji', 840],
    ['联系', 'lian xi', 840],
    ['消息', 'xiao xi', 850],
    ['微信', 'wei xin', 840],
    ['打开', 'da kai', 890],
    ['关闭', 'guan bi', 870],
    ['开启', 'kai qi', 850],
    ['设置', 'she zhi', 900],
    ['保存', 'bao cun', 890],
    ['取消', 'qu xiao', 870],
    ['确认', 'que ren', 880],
    ['确定', 'que ding', 890],
    ['返回', 'fan hui', 860],
    ['删除', 'shan chu', 860],
    ['修改', 'xiu gai', 860],
    ['更新', 'geng xin', 880],
    ['下载', 'xia zai', 870],
    ['安装', 'an zhuang', 860],
    ['重启', 'chong qi', 850],
    ['测试', 'ce shi', 890],
    ['调整', 'tiao zheng', 860],
    ['感觉', 'gan jue', 900],
    ['效果', 'xiao guo', 880],
    ['方式', 'fang shi', 840],
    ['方案', 'fang an', 870],
    ['功能', 'gong neng', 890],
    ['界面', 'jie mian', 880],
    ['布局', 'bu ju', 860],
    ['按钮', 'an niu', 870],
    ['选项', 'xuan xiang', 840],
    ['默认', 'mo ren', 860],
    ['切换', 'qie huan', 880],
    ['支持', 'zhi chi', 870],
    ['使用', 'shi yong', 890],
    ['选择', 'xuan ze', 880],
    ['直接', 'zhi jie', 890],
    ['自动', 'zi dong', 870],
    ['手动', 'shou dong', 850],
    ['自己', 'zi ji', 910],
    ['别人', 'bie ren', 840],
    ['意思', 'yi si', 870],
    ['原因', 'yuan yin', 840],
    ['结果', 'jie guo', 850],
    ['情况', 'qing kuang', 860],
    ['位置', 'wei zhi', 870],
    ['方向', 'fang xiang', 850],
    ['速度', 'su du', 860],
    ['声音', 'sheng yin', 850],
    ['温度', 'wen du', 850],
    ['电量', 'dian liang', 840],
    ['充电', 'chong dian', 850],
    ['电池', 'dian chi', 850],
    ['风扇', 'feng shan', 840],
    ['功耗', 'gong hao', 840],
    ['性能', 'xing neng', 850],
    ['显卡', 'xian ka', 840],
    ['内存', 'nei cun', 840],
    ['网络', 'wang luo', 850],
    ['延迟', 'yan chi', 840],

    // 设备 / 输入法高频
    ['电脑', 'dian nao', 920],
    ['手机', 'shou ji', 930],
    ['屏幕', 'ping mu', 900],
    ['键盘', 'jian pan', 920],
    ['鼠标', 'shu biao', 880],
    ['手柄', 'shou bing', 940],
    ['掌机', 'zhang ji', 920],
    ['触屏', 'chu ping', 910],
    ['触摸', 'chu mo', 840],
    ['输入', 'shu ru', 900],
    ['输入法', 'shu ru fa', 940],
    ['打字', 'da zi', 930],
    ['九宫格', 'jiu gong ge', 920],
    ['九键', 'jiu jian', 910],
    ['全键盘', 'quan jian pan', 870],
    ['候选', 'hou xuan', 870],
    ['联想', 'lian xiang', 860],
    ['拼音', 'pin yin', 890],
    ['汉字', 'han zi', 850],
    ['英文', 'ying wen', 860],
    ['中文', 'zhong wen', 880],
    ['数字', 'shu zi', 860],
    ['符号', 'fu hao', 850],
    ['标点', 'biao dian', 840],
    ['摇杆', 'yao gan', 880],
    ['按键', 'an jian', 890],
    ['轮盘', 'lun pan', 860],
    ['浮窗', 'fu chuang', 850],
    ['全屏', 'quan ping', 880],
    ['窗口', 'chuang kou', 860],
    ['焦点', 'jiao dian', 860],
    ['手感', 'shou gan', 890],
    ['顺手', 'shun shou', 860],
    ['方便', 'fang bian', 870],
    ['体验', 'ti yan', 870],
    ['快捷', 'kuai jie', 860],
    ['短语', 'duan yu', 870],
    ['自定义', 'zi ding yi', 880],

    // 游戏与联机高频
    ['游戏', 'you xi', 940],
    ['打游戏', 'da you xi', 950],
    ['玩游戏', 'wan you xi', 910],
    ['开黑', 'kai hei', 910],
    ['组队', 'zu dui', 880],
    ['副本', 'fu ben', 920],
    ['团本', 'tuan ben', 880],
    ['打本', 'da ben', 870],
    ['开怪', 'kai guai', 880],
    ['拉怪', 'la guai', 890],
    ['集火', 'ji huo', 890],
    ['输出', 'shu chu', 890],
    ['治疗', 'zhi liao', 880],
    ['辅助', 'fu zhu', 860],
    ['坦克', 'tan ke', 860],
    ['奶妈', 'nai ma', 870],
    ['大佬', 'da lao', 930],
    ['谢谢大佬', 'xie xie da lao', 910],
    ['拉一下', 'la yi xia', 890],
    ['复活', 'fu huo', 880],
    ['治疗一下', 'zhi liao yi xia', 830],
    ['注意走位', 'zhu yi zou wei', 840],
    ['走位', 'zou wei', 860],
    ['躲技能', 'duo ji neng', 850],
    ['技能', 'ji neng', 870],
    ['装备', 'zhuang bei', 890],
    ['换装备', 'huan zhuang bei', 860],
    ['掉落', 'diao luo', 850],
    ['任务', 'ren wu', 890],
    ['地图', 'di tu', 860],
    ['坐标', 'zuo biao', 860],
    ['传送', 'chuan song', 850],
    ['集合', 'ji he', 890],
    ['上车', 'shang che', 900],
    ['下线', 'xia xian', 890],
    ['上线', 'shang xian', 880],
    ['挂机', 'gua ji', 890],
    ['卡顿', 'ka dun', 890],
    ['掉帧', 'diao zhen', 900],
    ['帧率', 'zhen lv', 890],
    ['画面', 'hua mian', 870],
    ['画质', 'hua zhi', 870],
    ['掉线', 'diao xian', 870],
    ['重连', 'chong lian', 850],
    ['房号', 'fang hao', 860],
    ['密码', 'mi ma', 870],
    ['语音', 'yu yin', 860],
    ['开麦', 'kai mai', 850],
    ['闭麦', 'bi mai', 830],
    ['这把', 'zhe ba', 890],
    ['打完这把', 'da wan zhe ba', 910],
    ['再来一把', 'zai lai yi ba', 900],
    ['最后一把', 'zui hou yi ba', 890],
    ['先撤', 'xian che', 870],
    ['先走了', 'xian zou le', 880],
    ['等我一下', 'deng wo yi xia', 910],
    ['我来了', 'wo lai le', 900],
    ['马上到', 'ma shang dao', 900],
    ['没蓝了', 'mei lan le', 860],
    ['没血了', 'mei xue le', 860],
    ['别冲', 'bie chong', 850],
    ['稳住', 'wen zhu', 860],
    ['厉害了', 'li hai le', 870],
    ['牛逼', 'niu bi', 860],
    ['太强了', 'tai qiang le', 880],
    ['加油', 'jia you', 900],
    ['冲啊', 'chong a', 860],
    ['好耶', 'hao ye', 850],
    ['起飞', 'qi fei', 840],
    ['存档', 'cun dang', 880],
    ['读档', 'du dang', 850],
    ['通关', 'tong guan', 870],
    ['剧情', 'ju qing', 850],
    ['跳过', 'tiao guo', 860],
    ['联机', 'lian ji', 870],
    ['单机', 'dan ji', 860],
    ['手柄输入', 'shou bing shu ru', 900],
    ['触屏输入', 'chu ping shu ru', 890],

    // 更多常用双字词（提升盲打命中率）
    ['中国', 'zhong guo', 880],
    ['北京', 'bei jing', 830],
    ['上海', 'shang hai', 830],
    ['深圳', 'shen zhen', 820],
    ['天气', 'tian qi', 850],
    ['下雨', 'xia yu', 830],
    ['好吃', 'hao chi', 850],
    ['好玩', 'hao wan', 870],
    ['好难', 'hao nan', 830],
    ['太棒了', 'tai bang le', 860],
    ['不会', 'bu hui', 880],
    ['不能', 'bu neng', 880],
    ['不用', 'bu yong', 890],
    ['不要', 'bu yao', 900],
    ['不好', 'bu hao', 860],
    ['不对', 'bu dui', 870],
    ['不够', 'bu gou', 840],
    ['差不多', 'cha bu duo', 870],
    ['没问题', 'mei wen ti', 920],
    ['可以吗', 'ke yi ma', 890],
    ['好不好', 'hao bu hao', 860],
    ['是不是', 'shi bu shi', 890],
    ['有没有', 'you mei you', 890],
    ['行不行', 'xing bu xing', 850],
    ['算了', 'suan le', 870],
    ['得了', 'de le', 820],
    ['走吧', 'zou ba', 880],
    ['来吧', 'lai ba', 880],
    ['看吧', 'kan ba', 820],
    ['说吧', 'shuo ba', 830],
    ['快点', 'kuai dian', 880],
    ['慢点', 'man dian', 850],
    ['等等', 'deng deng', 870],
    ['看看', 'kan kan', 880],
    ['试试', 'shi shi', 890],
    ['说说', 'shuo shuo', 840],
    ['想想', 'xiang xiang', 840],
    ['听听', 'ting ting', 820],
    ['出去', 'chu qu', 850],
    ['进来', 'jin lai', 860],
    ['上去', 'shang qu', 850],
    ['下来', 'xia lai', 850],
    ['回来', 'hui lai', 870],
    ['回去', 'hui qu', 860],
    ['过来', 'guo lai', 870],
    ['过去', 'guo qu', 860],
    ['起来', 'qi lai', 880],
    ['出来', 'chu lai', 870],
    ['进去', 'jin qu', 860],
    ['看到', 'kan dao', 880],
    ['听到', 'ting dao', 850],
    ['找到', 'zhao dao', 870],
    ['得到', 'de dao', 840],
    ['做到', 'zuo dao', 840],
    ['买到', 'mai dao', 830],
    ['学到', 'xue dao', 820],
    ['告诉', 'gao su', 890],
    ['说话', 'shuo hua', 850],
    ['聊天', 'liao tian', 880],
    ['发消息', 'fa xiao xi', 860],
    ['视频', 'shi pin', 850],
    ['照片', 'zhao pian', 830],
    ['图片', 'tu pian', 840],
    ['文件', 'wen jian', 870],
    ['软件', 'ruan jian', 870],
    ['系统', 'xi tong', 880],
    ['程序', 'cheng xu', 850],
    ['版本', 'ban ben', 860],
    ['代码', 'dai ma', 850],
    ['设计', 'she ji', 860],
    ['颜色', 'yan se', 840],
    ['大小', 'da xiao', 850],
    ['高度', 'gao du', 820],
    ['宽度', 'kuan du', 820],
    ['透明', 'tou ming', 840],
    ['缩放', 'suo fang', 850],
    ['拖动', 'tuo dong', 840],
    ['点击', 'dian ji', 860],
    ['长按', 'chang an', 850],
    ['滑动', 'hua dong', 840],
    ['确认键', 'que ren jian', 830],
    ['方向键', 'fang xiang jian', 840],
    ['退格', 'tui ge', 840],
    ['空格', 'kong ge', 850],
    ['回车', 'hui che', 840],
    ['上屏', 'shang ping', 850],
    ['清零', 'qing ling', 810],
    ['清空', 'qing kong', 850],
    ['恢复', 'hui fu', 850],
    ['正常', 'zheng chang', 870],
    ['异常', 'yi chang', 840],
    ['成功', 'cheng gong', 870],
    ['失败', 'shi bai', 850],
    ['完成', 'wan cheng', 870],
    ['开始吧', 'kai shi ba', 870],
    ['搞定', 'gao ding', 890],
    ['安排', 'an pai', 860],
    ['舒服', 'shu fu', 840],
    ['漂亮', 'piao liang', 840],
    ['帅气', 'shuai qi', 820],
    ['可爱', 'ke ai', 850],
    ['有趣', 'you qu', 830],
    ['好玩', 'hao wan', 860],
    ['无聊', 'wu liao', 840],
    ['有点', 'you dian', 880],
    ['太多', 'tai duo', 850],
    ['太少', 'tai shao', 820],
    ['很好', 'hen hao', 890],
    ['还行', 'hai xing', 870],
    ['一般', 'yi ban', 850],
    ['不错', 'bu cuo', 890],
    ['太快', 'tai kuai', 840],
    ['太慢', 'tai man', 840],
    ['刚才', 'gang cai', 860],
    ['以后', 'yi hou', 860],
    ['以前', 'yi qian', 850],
    ['最近', 'zui jin', 870],
    ['马上', 'ma shang', 890],
    ['突然', 'tu ran', 840],
    ['终于', 'zhong yu', 850],
    ['其实', 'qi shi', 870],
    ['果然', 'guo ran', 830],
    ['居然', 'ju ran', 820],
    ['顺便', 'shun bian', 840],
    ['反正', 'fan zheng', 860],
    ['大概', 'da gai', 840],
    ['估计', 'gu ji', 840],
    ['应该没问题', 'ying gai mei wen ti', 850],
    ['我先', 'wo xian', 860],
    ['你先', 'ni xian', 850],
    ['我去', 'wo qu', 870],
    ['我在', 'wo zai', 870],
    ['我要', 'wo yao', 870],
    ['我想', 'wo xiang', 880],
    ['我有', 'wo you', 850],
    ['你是', 'ni shi', 850],
    ['你在', 'ni zai', 860],
    ['你要', 'ni yao', 850],
    ['你好啊', 'ni hao a', 860],
    ['在吗', 'zai ma', 890],
    ['干嘛', 'gan ma', 880],
    ['咋了', 'za le', 860],
    ['怎么了', 'zen me le', 880],
    ['啥意思', 'sha yi si', 860],
    ['真的吗', 'zhen de ma', 870],
    ['太好了', 'tai hao le', 880],
    ['辛苦了', 'xin ku le', 870],
    ['没毛病', 'mei mao bing', 860],
    ['安排上', 'an pai shang', 850],
    ['冲冲冲', 'chong chong chong', 850],
    ['开打', 'kai da', 850],
    ['撤退', 'che tui', 840],
    ['等等我', 'deng deng wo', 890],
    ['拉我', 'la wo', 870],
    ['救我', 'jiu wo', 870],
    ['看我', 'kan wo', 840],
    ['跟我', 'gen wo', 850],
    ['帮下忙', 'bang xia mang', 850],
    ['打不过', 'da bu guo', 860],
    ['过不去', 'guo bu qu', 840],
    ['进不去', 'jin bu qu', 840],
    ['打不开', 'da bu kai', 850],
    ['看不清', 'kan bu qing', 840],
    ['太小了', 'tai xiao le', 840],
    ['太大了', 'tai da le', 840],
    ['好多了', 'hao duo le', 860],
    ['差不多了', 'cha bu duo le', 850],
    ['行吧', 'xing ba', 860],
    ['好呀', 'hao ya', 860],
    ['好哒', 'hao da', 850],
    ['收到啦', 'shou dao la', 850],
    ['明白啦', 'ming bai la', 840],
    ['晚上好', 'wan shang hao', 850],
    ['早上好', 'zao shang hao', 850],
    ['下午好', 'xia wu hao', 830],
    ['明天见', 'ming tian jian', 860],
    ['回头见', 'hui tou jian', 840],
    ['下次见', 'xia ci jian', 840],
    ['一路顺风', 'yi lu shun feng', 830],
    ['玩得开心', 'wan de kai xin', 850],
    ['早点休息', 'zao dian xiu xi', 860],
    // 补充真人高频词与短语
    ['我是', 'wo shi', 980],
    ['你是', 'ni shi', 960],
    ['他是', 'ta shi', 920],
    ['这是', 'zhe shi', 950],
    ['那是', 'na shi', 930],
    ['好人', 'hao ren', 920],
    ['坏人', 'huai ren', 860],
    ['真好用', 'zhen hao yong', 920],
    ['非常好', 'fei chang hao', 930],
    ['太慢了', 'tai man le', 880],
    ['太快了', 'tai kuai le', 880],
    ['等会儿', 'deng hui er', 890],
    ['吃什么', 'chi shen me', 920],
    ['玩什么', 'wan shen me', 910],
    ['去哪里', 'qu na li', 910],
    ['怎么用', 'zen me yong', 920],
    ['点不动', 'dian bu dong', 900],
    ['不好看', 'bu hao kan', 890],
    ['好看多了', 'hao kan duo le', 890],
    ['可以了', 'ke yi le', 910],
    ['不用谢', 'bu yong xie', 900],
    ['晚点聊', 'wan dian liao', 880],
    ['一起玩', 'yi qi wan', 920],
    ['开一局', 'kai yi ju', 900],
    ['再打一把', 'zai da yi ba', 910],
    ['先吃饭', 'xian chi fan', 900],
    ['洗个澡', 'xi ge zao', 870],
    ['睡觉了', 'shui jiao le', 900],
    ['上班', 'shang ban', 900],
    ['下班', 'xia ban', 910],
    ['放假', 'fang jia', 890],
    ['周末', 'zhou mo', 900],
    ['截图', 'jie tu', 890],
    ['复制', 'fu zhi', 900],
    ['粘贴', 'zhan tie', 890],
    ['搜索', 'sou suo', 900],
    ['浏览器', 'liu lan qi', 880],
    ['设置页', 'she zhi ye', 880],
    ['总控', 'zong kong', 890],
    ['侧栏', 'ce lan', 890],
    ['快捷轮盘', 'kuai jie lun pan', 890],
    ['屏幕键盘', 'ping mu jian pan', 910],
    ['手柄键盘', 'shou bing jian pan', 910],
    ['触屏键盘', 'chu ping jian pan', 910],
    ['西安', 'xi an', 900],
    ['先', 'xian', 780],
    ['真的好用', 'zhen de hao yong', 910],
    ['好东西', 'hao dong xi', 870],
    ['怎么样了', 'zen me yang le', 880],
    ['没电了', 'mei dian le', 890],
    ['充电器', 'chong dian qi', 860],
    ['不知道', 'bu zhi dao', 950],
    ['我知道', 'wo zhi dao', 940],
    ['我觉得', 'wo jue de', 950],
    ['我想玩', 'wo xiang wan', 900],
    ['我先去', 'wo xian qu', 890],
    ['我来了', 'wo lai le', 910],
    ['你在吗', 'ni zai ma', 910],
    ['干什么', 'gan shen me', 900],
    ['一起去', 'yi qi qu', 900],
    ['太卡了', 'tai ka le', 900],
    ['真不错', 'zhen bu cuo', 910],
    ['非常好用', 'fei chang hao yong', 920],
    ['很好用', 'hen hao yong', 920],
    ['不客气', 'bu ke qi', 880],
    ['没问题啊', 'mei wen ti a', 860],
    ['快上线', 'kuai shang xian', 890],
    ['来开黑', 'lai kai hei', 890],
    ['打团本', 'da tuan ben', 870],
    ['打副本', 'da fu ben', 880],
    ['拉怪了', 'la guai le', 860],
    ['看地图', 'kan di tu', 860],
    ['发坐标', 'fa zuo biao', 860],
    ['发密码', 'fa mi ma', 860],
    ['开语音', 'kai yu yin', 860],
    ['进房间', 'jin fang jian', 870],
    ['调一下', 'tiao yi xia', 890],
    ['试一下', 'shi yi xia', 910],
    ['看一下', 'kan yi xia', 920],
    ['说一下', 'shuo yi xia', 890],
    ['改一下', 'gai yi xia', 900],
    ['加进去', 'jia jin qu', 890],
    ['保存好', 'bao cun hao', 870],
    ['有点慢', 'you dian man', 870],
    ['有点快', 'you dian kuai', 870],
    ['有点小', 'you dian xiao', 880],
    ['有点大', 'you dian da', 880],
    ['挺好的', 'ting hao de', 900],
    ['还不错', 'hai bu cuo', 900],
    ['真厉害', 'zhen li hai', 880],
    ['太好了', 'tai hao le', 900],
    ['不行啊', 'bu xing a', 860],
    ['好的呢', 'hao de ne', 880],
    ['收到啦', 'shou dao la', 870],
    ['略微', 'lue wei', 800],
    ['战略', 'zhan lue', 820],
    ['忽略', 'hu lue', 840],
    ['虐菜', 'nue cai', 820],
    ['残忍', 'can ren', 780],
    ['绿色', 'lv se', 840],
    ['女生', 'nv sheng', 850],
    ['女孩', 'nv hai', 830],
    ['旅游', 'lv you', 860],
    ['效率', 'xiao lv', 840],
    ['嫌弃', 'xian qi', 930],
    ['嫌弃我', 'xian qi wo', 940],
    ['小气', 'xiao qi', 900],
    ['小气鬼', 'xiao qi gui', 880],
    ['生气', 'sheng qi', 920],
    ['难过', 'nan guo', 890],
    ['全拼', 'quan pin', 930],
    ['双拼', 'shuang pin', 910],
    ['手写', 'shou xie', 890],
    ['奶茶', 'nai cha', 910],
    ['火锅', 'huo guo', 910],
    ['烧烤', 'shao kao', 900],
    ['外卖', 'wai mai', 910],
    ['快递', 'kuai di', 900],
    ['上分', 'shang fen', 900],
    ['掉分', 'diao fen', 890],
    ['连胜', 'lian sheng', 890],
    ['连败', 'lian bai', 880],
    ['打野', 'da ye', 890],
    ['中单', 'zhong dan', 890],
    ['上单', 'shang dan', 890],
    ['射手', 'she shou', 890],
    ['团战', 'tuan zhan', 890],
    ['水晶', 'shui jing', 880],
    ['外设', 'wai she', 880],
    ['刷新率', 'shua xin lv', 900],
    ['分辨率', 'fen bian lv', 900],
    ['显卡坞', 'xian ka wu', 900],
    ['散热', 'san re', 890],
    ['静音', 'jing yin', 890],
    ['狂暴', 'kuang bao', 880],
    ['满血', 'man xue', 890],
    ['省电', 'sheng dian', 900],
    ['均衡', 'jun heng', 890],
    ['怎么办', 'zen me ban', 930],
    ['不好用', 'bu hao yong', 920],
    ['还可以', 'hai ke yi', 920],
    ['厉害了', 'li hai le', 890],
    ['太棒了', 'tai bang le', 890],
    ['真的吗', 'zhen de ma', 900],
    ['不会吧', 'bu hui ba', 890],
    ['别嫌弃', 'bie xian qi', 880]
  ];

  // 常用后续联想词
  var PREDICTIONS = {
    '我': ['们', '的', '在', '去', '来', '要', '想', '先', '觉得', '知道', '也', '会'],
    '你': ['好', '们', '的', '在', '去', '要', '先', '看', '说', '觉得', '有', '呢'],
    '他': ['们', '的', '在', '说', '去', '来', '也', '要'],
    '她': ['们', '的', '在', '说', '去', '来'],
    '这': ['个', '里', '样', '把', '边', '次', '种', '么'],
    '那': ['个', '里', '就', '样', '边', '好', '行'],
    '好': ['的', '啊', '呀', '哒', '看', '用', '玩', '吃', '耶', '像'],
    '不': ['是', '行', '会', '要', '用', '错', '过', '好', '能', '对', '知道'],
    '没': ['有', '事', '关系', '问题', '蓝了', '血了', '毛病'],
    '打': ['游戏', '副本', '字', '开', '完这把', '不过', '怪', '本'],
    '开': ['黑', '始', '怪', '心', '启', '麦', '打'],
    '谢': ['谢', '谢大佬', '谢你', '了'],
    '等': ['一下', '我', '等', '等我', '下', '会儿'],
    '拉': ['一下', '怪', '我', '人'],
    '集': ['火', '合'],
    '副': ['本'],
    '手': ['柄', '机', '感', '动'],
    '触': ['屏', '摸'],
    '键': ['盘', '位'],
    '屏': ['幕', '蔽'],
    '输': ['入法', '入', '出'],
    '九': ['宫格', '键'],
    '今': ['天', '晚', '年'],
    '明': ['白', '天', '天见', '年'],
    '晚': ['上', '安', '上好'],
    '早': ['上', '安', '上好', '点休息'],
    '吃': ['饭', '啥', '点'],
    '睡': ['觉', '了'],
    '先': ['撤', '走了', '等一下', '去', '试试'],
    '太': ['好了', '强了', '棒了', '快', '慢', '小了', '大了'],
    '真': ['的', '的吗', '不错', '好玩'],
    '可': ['以', '以吗', '能', '爱'],
    '怎': ['么', '么样', '么了'],
    '什': ['么'],
    '收': ['到', '到啦', '起'],
    '再': ['来一把', '见', '试试'],
    '最': ['后一把', '近', '好'],
    '帮': ['我', '忙', '下忙'],
    '快': ['点', '捷', '来'],
    '马': ['上', '上到'],
    '搞': ['定'],
    '安': ['排', '全', '装'],
    '玩': ['游戏', '得开心'],
    '卡': ['顿', '住了'],
    '掉': ['帧', '线', '落'],
    '游': ['戏'],
    '电': ['脑', '量', '池'],
    '问': ['题'],
    '大': ['佬', '家', '小', '概'],
    '朋': ['友'],
    '有': ['点', '没有', '趣', '空'],
    '来': ['吧', '了', '一下'],
    '走': ['吧', '位', '了'],
    '看': ['看', '我', '不清', '吧'],
    '试': ['试', '一下'],
    '说': ['吧', '说', '话']
  };

  // 高频音节优先级表（数值越大越靠前，根治字母序把 shi/hao/wo/ni 挤掉的问题）
  var SYLLABLE_PRIORITY = {};
  [
    // 顶级高频（约 100 音节，按常用度递增/赋予高权）
    'de','shi','yi','wo','ni','le','bu','zai','you','zhe','ta','hao','men','ge','da','ren','lai','shuo','qu','dao',
    'kan','zhi','hui','yao','neng','jiu','dou','he','ye','ke','wei','zhong','guo','shang','xia','tian','xian','dian',
    'shou','you','xi','wan','jin','ming','deng','xie','qing','gei','ba','ma','ne','a','na','shen','me','zen','mei',
    'hen','hai','dan','yin','suo','jing','zheng','xu','xiang','jue','ren','ying','gai','zuo','guo','zi','ji','chu',
    'ru','li','sheng','yong','fa','shu','ru','da','zi','kai','guan','she','zhi','shi','jian','wen','ti','dong','fang',
    'xing','gao','xiao','duo','shao','kuai','man','xin','jiu','lao','zhen','tai','feichang','fei','chang','bie','dui',
    'cuo','qing','zhan','tu','lve','lue','nve','nue','lv','nv','er','an','ai','ao','bai','ban','bang','bao','bei','ben',
    'bi','bian','biao','bing','bo','cai','can','cao','ce','cha','chan','chao','che','chen','cheng','chi','chong','chou',
    'chuan','chuang','chui','ci','cong','cui','cun','dai','dan','dang','diao','ding','dong','du','duan','dun','fa','fan',
    'fang','fen','feng','fu','gan','gang','ge','gen','geng','gong','gou','gu','gua','guai','guan','guang','gui','ha',
    'han','hao','hei','hong','hou','hu','hua','huai','huan','huang','huo','jia','jiang','jiao','jie','jiong','ju','jue',
    'jun','ka','kan','kao','ken','kong','kou','ku','kuai','kuan','kuang','kui','kun','la','lan','lang','lei','leng','lian',
    'liang','liao','lie','lin','ling','liu','long','lou','lu','luan','lun','luo','mai','man','mang','mao','mi','mian',
    'miao','min','mo','mu','nan','nao','nei','nin','niu','nong','nu','nuan','pa','pai','pan','pao','pei','peng','pi','pian',
    'piao','pin','ping','po','pu','qi','qian','qiang','qiao','qie','qin','qiong','qiu','quan','que','qun','ran','rang','re',
    'reng','ri','rong','rou','ruan','sa','sai','san','sao','se','sha','shan','shao','she','shei','shui','shun','si','song',
    'su','suan','sui','sun','ta','tan','tang','tao','te','teng','ti','tiao','tie','ting','tong','tou','tuan','tui','tuo',
    'wa','wai','wang','weng','wu','xia','xiong','xiu','xuan','xue','xun','ya','yan','yang','ye','yin','yong','yuan','yue',
    'yun','za','zan','zao','ze','zeng','zha','zhan','zhang','zhao','zong','zou','zu','zui','zun'
  ].forEach(function (syl, idx, arr) {
    if (!SYLLABLE_PRIORITY[syl]) {
      SYLLABLE_PRIORITY[syl] = Math.max(10, 420 - idx * 2);
    }
  });
  // 关键易混九键组强校准（保证真人习惯排第 1）
  var KEY_BOOST = {
    'shi': 1000, 'de': 1000, 'wo': 1000, 'ni': 1000, 'hao': 1000, 'zai': 990, 'zhe': 990,
    'you': 990, 'men': 990, 'yi': 990, 'bu': 990, 'le': 985, 'ren': 985, 'da': 985, 'ta': 980,
    'jin': 970, 'tian': 975, 'wan': 970, 'shang': 975, 'qi': 965, 'xi': 965, 'ge': 970,
    'shu': 960, 'ru': 960, 'fa': 960, 'zhen': 965, 'yong': 965, 'he': 965, 'la': 950,
    'xie': 960, 'deng': 960, 'ma': 965, 'ba': 960, 'ne': 950, 'a': 960, 'ke': 965, 'qu': 965,
    'lai': 965, 'shuo': 965, 'kan': 965, 'zhi': 965, 'hui': 965, 'yao': 965, 'jiu': 965,
    'dou': 960, 'ye': 960, 'mei': 965, 'hen': 965, 'hai': 960, 'na': 960, 'wei': 960, 'an': 950,
    'zuo': 955, 'guo': 960, 'dao': 960, 'xian': 975, 'xiao': 972, 'zhan': 950, 'qi': 975, 'dian': 960, 'shou': 965, 'bing': 955,
    'ping': 950, 'jian': 955, 'pan': 950, 'chu': 955, 'zi': 955, 'jie': 950, 'ming': 950,
    'bai': 945, 'ting': 945, 'gao': 950, 'xiao': 950, 'duo': 950, 'shao': 945, 'kuai': 950,
    'man': 940, 'kai': 955, 'guan': 950, 'she': 945, 'chang': 950, 'shen': 960, 'me': 960,
    'zen': 955, 'yang': 950, 'neng': 955, 'xiang': 955, 'jue': 950, 'bing': 950, 'guo': 955,
    'zhong': 960, 'dan': 950, 'yin': 950, 'suo': 950, 'ri': 820, 'pi': 820, 'si': 880, 'mi': 820,
    'shui': 970, 'chui': 910, 'zhui': 910, 'zhuo': 910, 'shuang': 925, 'chuang': 920, 'zhuang': 925,
    'huai': 920, 'guai': 915, 'duan': 920, 'tuan': 910, 'luan': 915, 'suan': 930, 'quan': 940,
    'xuan': 935, 'juan': 915, 'yuan': 945, 'chuan': 930, 'zhuan': 935, 'sheng': 955, 'cheng': 955,
    'zheng': 955, 'shao': 945, 'chao': 930, 'zhao': 950, 'chou': 915, 'zhou': 935, 'shan': 940,
    'chan': 925, 'qiao': 925, 'jiao': 955, 'biao': 940, 'diao': 935, 'tiao': 940, 'liao': 940,
    'dui': 960, 'zui': 955, 'sui': 930, 'tui': 925, 'gui': 930, 'gei': 965, 'bei': 950, 'fei': 945,
    'lei': 950, 'pei': 930, 'hei': 920, 'zou': 955, 'tou': 940, 'lou': 925, 'gou': 940, 'kou': 935,
    'hou': 955, 'jiu': 965, 'liu': 945, 'niu': 935, 'qiu': 935, 'xiu': 935, 'diu': 920,
    'chi': 955, 'zhu': 950, 'ru': 940, 'zu': 935, 'cu': 915, 'su': 935, 'tu': 930, 'du': 945,
    'lu': 945, 'pu': 925, 'mu': 935, 'fu': 950, 'gu': 940, 'ku': 935, 'hu': 945, 'wu': 955,
    'ju': 950, 'xu': 945, 'yu': 960,
    'oi': 0, 'yo': 400, 'zh': 0
  };
  Object.keys(KEY_BOOST).forEach(function (k) {
    if (KEY_BOOST[k] > 0) SYLLABLE_PRIORITY[k] = KEY_BOOST[k];
  });

  function sylPrio(syl) {
    return SYLLABLE_PRIORITY[syl] || 150;
  }

  function normalizePinyinInput(raw) {
    return (raw || '')
      .toLowerCase()
      .replace(/lve/g, 'lue')
      .replace(/nve/g, 'nue');
  }

  // 接入可选外部大词库（MIT 开源词库 ime-dict.js：25k 词 / 8.6k 字）
  var EXT_DICT = null;
  try {
    if (typeof window !== 'undefined' && window.MaxToolImeDict) {
      EXT_DICT = window.MaxToolImeDict;
    } else if (typeof self !== 'undefined' && self.MaxToolImeDict) {
      EXT_DICT = self.MaxToolImeDict;
    } else if (typeof require === 'function') {
      EXT_DICT = require('./ime-dict.js');
    }
  } catch (e) {
    EXT_DICT = null;
  }

  if (EXT_DICT && EXT_DICT.syllables) {
    Object.keys(EXT_DICT.syllables).forEach(function (syl) {
      var extChars = EXT_DICT.syllables[syl] || '';
      var cur = RAW_SYLLABLES[syl] || '';
      if (!cur) {
        RAW_SYLLABLES[syl] = extChars;
      } else {
        var seenC = {};
        var merged = '';
        for (var i = 0; i < cur.length; i++) {
          if (!seenC[cur[i]]) { seenC[cur[i]] = true; merged += cur[i]; }
        }
        for (var j = 0; j < extChars.length; j++) {
          if (!seenC[extChars[j]]) { seenC[extChars[j]] = true; merged += extChars[j]; }
        }
        RAW_SYLLABLES[syl] = merged;
      }
    });
  }

  if (EXT_DICT && Array.isArray(EXT_DICT.words)) {
    for (var dw = 0; dw < EXT_DICT.words.length; dw++) {
      var item = EXT_DICT.words[dw];
      if (typeof item === 'string') {
        var sp = item.split('|');
        if (sp.length >= 2) RAW_WORDS.push([sp[0], sp[1], parseInt(sp[2], 10) || 500]);
      }
    }
  }

  // 构建索引
  var ALL_SYLLABLES = Object.keys(RAW_SYLLABLES).sort(function (a, b) {
    return sylPrio(b) - sylPrio(a);
  });
  var SYLLABLE_SET = {};
  var T9_SYLLABLE_INDEX = {}; // digits -> [syllable...]（按频率降序）
  var T9_PREFIX_INDEX = {};   // prefix digits -> [syllable...]（按频率降序）

  ALL_SYLLABLES.forEach(function (syl) {
    SYLLABLE_SET[syl] = true;
    var d = toDigits(syl);
    if (!T9_SYLLABLE_INDEX[d]) T9_SYLLABLE_INDEX[d] = [];
    T9_SYLLABLE_INDEX[d].push(syl);
    for (var i = 1; i <= d.length; i++) {
      var pre = d.slice(0, i);
      if (!T9_PREFIX_INDEX[pre]) T9_PREFIX_INDEX[pre] = [];
      if (T9_PREFIX_INDEX[pre].indexOf(syl) === -1) T9_PREFIX_INDEX[pre].push(syl);
    }
  });

  // 词组索引
  var WORD_BY_PINYIN = {};       // "wo men" -> [...]
  var WORD_BY_COMPACT = {};      // "women" -> [...]
  var WORD_BY_DIGITS = {};       // "96636" -> [...]
  var WORD_BY_INITIALS = {};     // "wm" -> [...]
  var WORD_BY_T9_INITIALS = {};  // "96" -> [...]（T9 九键简拼）

  function pushIdx(map, key, entry) {
    if (!map[key]) map[key] = [];
    map[key].push(entry);
  }

  function isZeroInitialSplitConflict(parts) {
    for (var i = 0; i < parts.length - 1; i++) {
      var cur = parts[i];
      var next = parts[i + 1];
      if (!cur || !next) continue;
      if (/^[aoe]/.test(next) && SYLLABLE_SET[cur + next]) {
        return true;
      }
    }
    return false;
  }

  var SEEN_WORD = {};
  RAW_WORDS.forEach(function (row) {
    var text = row[0];
    var pinyin = normalizePinyinInput(row[1]).trim();
    var score = row[2] || 500;
    var sig = text + '|' + pinyin;
    if (SEEN_WORD[sig]) return;
    SEEN_WORD[sig] = true;

    var parts = pinyin.split(/\s+/);
    var compact = parts.join('');
    var digits = toDigits(compact);
    var initials = parts.map(function (p) { return p[0]; }).join('');
    var t9Initials = toDigits(initials);
    var ambiguousZeroSplit = isZeroInitialSplitConflict(parts);
    var entry = {
      text: text,
      pinyin: parts.join("'"),
      parts: parts,
      compact: compact,
      digits: digits,
      initials: initials,
      t9Initials: t9Initials,
      ambiguousZeroSplit: ambiguousZeroSplit,
      score: score,
      len: text.length
    };
    pushIdx(WORD_BY_PINYIN, parts.join(' '), entry);
    pushIdx(WORD_BY_COMPACT, compact, entry);
    pushIdx(WORD_BY_DIGITS, digits, entry);
    if (initials.length >= 2) {
      pushIdx(WORD_BY_INITIALS, initials, entry);
      pushIdx(WORD_BY_T9_INITIALS, t9Initials, entry);
    }
  });

  // 对所有词组桶按频率降序预排序
  [WORD_BY_PINYIN, WORD_BY_COMPACT, WORD_BY_DIGITS, WORD_BY_INITIALS, WORD_BY_T9_INITIALS].forEach(function (map) {
    Object.keys(map).forEach(function (k) {
      map[k].sort(function (a, b) { return b.score - a.score; });
    });
  });

  // 单字高频权重（音节内靠前的字分数高，并叠加音节本身常用度）
  var CHAR_SCORE = {};
  ALL_SYLLABLES.forEach(function (syl) {
    var chars = RAW_SYLLABLES[syl];
    var sp = sylPrio(syl);
    for (var i = 0; i < chars.length; i++) {
      var ch = chars[i];
      var s = Math.max(80, 740 - i * 42) + Math.round(sp * 0.28);
      if (!CHAR_SCORE[syl]) CHAR_SCORE[syl] = {};
      CHAR_SCORE[syl][ch] = s;
    }
  });

  // 读取/保存动态调频、双词搭配、自造词与模糊音
  var USER_WORDS_KEY = 'maxtool_ime_user_words_v1';
  var BIGRAM_KEY = 'maxtool_ime_bigram_v1';
  var FUZZY_KEY = 'maxtool_ime_fuzzy_v1';
  var userFreq = {};
  var userBigram = {};
  var userWords = [];
  var fuzzyEnabled = false;
  var cacheVersion = 0;
  var queryCache = {};
  var queryCacheKeys = [];
  var QUERY_CACHE_LIMIT = 80;

  function cacheGet(key) {
    if (Object.prototype.hasOwnProperty.call(queryCache, key)) {
      var idx = queryCacheKeys.indexOf(key);
      if (idx >= 0) {
        queryCacheKeys.splice(idx, 1);
        queryCacheKeys.push(key);
      }
      return queryCache[key];
    }
    return null;
  }
  function cacheSet(key, val) {
    if (!Object.prototype.hasOwnProperty.call(queryCache, key)) {
      queryCacheKeys.push(key);
    }
    queryCache[key] = val;
    if (queryCacheKeys.length > QUERY_CACHE_LIMIT) {
      var oldest = queryCacheKeys.shift();
      delete queryCache[oldest];
    }
  }
  function invalidateCache() {
    cacheVersion++;
    queryCache = {};
    queryCacheKeys = [];
  }

  // 构建词库动态前缀联想索引（单字/双字 -> 后续高频后缀）
  var DICT_PRED_INDEX = {};
  (function buildDictPredIndex() {
    var rawBuckets = {};
    RAW_WORDS.forEach(function (row) {
      var t = row[0];
      var sc = row[2] || 500;
      if (!t || t.length < 2 || t.length > 4) return;
      var k1 = t.slice(0, 1);
      var s1 = t.slice(1);
      if (!rawBuckets[k1]) rawBuckets[k1] = {};
      if (!rawBuckets[k1][s1] || rawBuckets[k1][s1] < sc) rawBuckets[k1][s1] = sc;
      if (t.length >= 3) {
        var k2 = t.slice(0, 2);
        var s2 = t.slice(2);
        if (!rawBuckets[k2]) rawBuckets[k2] = {};
        if (!rawBuckets[k2][s2] || rawBuckets[k2][s2] < sc) rawBuckets[k2][s2] = sc;
      }
    });
    Object.keys(rawBuckets).forEach(function (k) {
      var map = rawBuckets[k];
      var arr = Object.keys(map).map(function (s) { return { suffix: s, score: map[s] }; });
      arr.sort(function (a, b) { return b.score - a.score; });
      DICT_PRED_INDEX[k] = arr.slice(0, k.length === 1 ? 10 : 6).map(function (x) { return x.suffix; });
    });
  })();

  // 中英混输高频英文词 & T9 常见数字梗
  var MIXED_EN_WORDS = {
    fps: 'FPS', wifi: 'WiFi', hdr: 'HDR', tdp: 'TDP', gpu: 'GPU', cpu: 'CPU', vrr: 'VRR',
    ssd: 'SSD', ram: 'RAM', usb: 'USB', hdmi: 'HDMI', bios: 'BIOS', steam: 'Steam',
    xbox: 'Xbox', ps5: 'PS5', maxtool: 'MaxTool', gpd: 'GPD', rog: 'ROG', windows: 'Windows',
    ok: 'OK', gg: 'GG', boss: 'Boss', npc: 'NPC', buff: 'Buff', dps: 'DPS', afk: 'AFK',
    mvp: 'MVP', pvp: 'PvP', pve: 'PvE', rpg: 'RPG', dlss: 'DLSS', fsr: 'FSR', obs: 'OBS',
    oled: 'OLED', qq: 'QQ', vip: 'VIP', lol: 'LOL', gta: 'GTA', ai: 'AI', app: 'App',
    api: 'API', pdf: 'PDF', png: 'PNG', jpg: 'JPG', mp4: 'MP4', http: 'http', https: 'https'
  };
  var ICONIC_T9_NUMS = {
    '666': 2950, '6666': 2950, '233': 2950, '2333': 2950,
    '520': 2850, '888': 2850, '999': 2850, '555': 2600
  };

  // QWERTY 邻键表（用于 26 键误触纠错）
  var QWERTY_ADJ = {
    q: 'wa', w: 'qeas', e: 'wrsd', r: 'etdf', t: 'ryfg', y: 'tugh', u: 'yihj', i: 'uojk', o: 'ipkl', p: 'ol',
    a: 'qwsz', s: 'qweadzx', d: 'wersfxc', f: 'ertdgcv', g: 'rtyfhvb', h: 'tyugjbn', j: 'yuihknm', k: 'uiojlm', l: 'iopk',
    z: 'asx', x: 'zsdc', c: 'xdfv', v: 'cfgb', b: 'vghn', n: 'bhjm', m: 'njk'
  };

  function isHanString(s) {
    return /^[\u4e00-\u9fa5]+$/.test(s || '');
  }

  function registerUserWord(text, pinyinStr, count) {
    if (!text || text.length < 2 || !pinyinStr) return;
    var norm = normalizePinyinInput(String(pinyinStr).replace(/'/g, ' ')).trim();
    var parts = norm.split(/\s+/).filter(Boolean);
    if (parts.length !== text.length) return;
    for (var p = 0; p < parts.length; p++) {
      if (!SYLLABLE_SET[parts[p]]) return;
    }
    var compact = parts.join('');
    var digits = toDigits(compact);
    var initials = parts.map(function (x) { return x[0]; }).join('');
    var t9Initials = toDigits(initials);
    var score = 1080 + Math.min((count || 1) * 120, 900);
    var entryKey = text + '|' + parts.join(' ');
    var buckets = [
      [WORD_BY_PINYIN, parts.join(' ')],
      [WORD_BY_COMPACT, compact],
      [WORD_BY_DIGITS, digits],
      [WORD_BY_INITIALS, initials],
      [WORD_BY_T9_INITIALS, t9Initials]
    ];
    if (SEEN_WORD[entryKey]) {
      // 更新现有用户词条权重
      buckets.forEach(function (pair) {
        var list = pair[0][pair[1]];
        if (!list) return;
        for (var i = 0; i < list.length; i++) {
          if (list[i].text === text) {
            if (score > list[i].score) list[i].score = score;
          }
        }
        list.sort(function (a, b) { return b.score - a.score; });
      });
      return;
    }
    SEEN_WORD[entryKey] = true;
    var entry = {
      text: text,
      pinyin: parts.join("'"),
      parts: parts,
      compact: compact,
      digits: digits,
      initials: initials,
      t9Initials: t9Initials,
      ambiguousZeroSplit: isZeroInitialSplitConflict(parts),
      score: score,
      len: text.length,
      isUserWord: true
    };
    buckets.forEach(function (pair, bi) {
      if (bi >= 3 && initials.length < 2) return;
      pushIdx(pair[0], pair[1], entry);
      pair[0][pair[1]].sort(function (a, b) { return b.score - a.score; });
    });
  }

  function loadStorage() {
    try {
      if (typeof localStorage === 'undefined') return;
      var raw = localStorage.getItem(STORAGE_KEY);
      if (raw) userFreq = JSON.parse(raw) || {};
      var rawBg = localStorage.getItem(BIGRAM_KEY);
      if (rawBg) userBigram = JSON.parse(rawBg) || {};
      var rawUw = localStorage.getItem(USER_WORDS_KEY);
      if (rawUw) {
        var parsed = JSON.parse(rawUw);
        if (Array.isArray(parsed)) {
          userWords = parsed.slice(0, 300);
          userWords.forEach(function (w) {
            if (w && w.text && w.pinyin) registerUserWord(w.text, w.pinyin, w.count || 1);
          });
        }
      }
      var rawFz = localStorage.getItem(FUZZY_KEY);
      if (rawFz === '1') fuzzyEnabled = true;
    } catch (e) { /* ignore */ }
  }
  function saveFreq() {
    try {
      if (typeof localStorage !== 'undefined') {
        var merged = {};
        try {
          var raw = localStorage.getItem(STORAGE_KEY);
          if (raw) {
            var disk = JSON.parse(raw);
            if (disk && typeof disk === 'object') {
              Object.keys(disk).forEach(function (k) { merged[k] = disk[k]; });
            }
          }
        } catch (e2) { /* ignore */ }
        Object.keys(userFreq).forEach(function (k) {
          merged[k] = Math.max(Number(merged[k] || 0), Number(userFreq[k] || 0));
        });
        userFreq = merged;
        localStorage.setItem(STORAGE_KEY, JSON.stringify(userFreq));
      }
    } catch (e) { /* ignore */ }
  }
  function saveBigram() {
    try {
      if (typeof localStorage !== 'undefined') {
        var merged = {};
        try {
          var raw = localStorage.getItem(BIGRAM_KEY);
          if (raw) {
            var disk = JSON.parse(raw);
            if (disk && typeof disk === 'object') {
              Object.keys(disk).forEach(function (k) { merged[k] = disk[k]; });
            }
          }
        } catch (e2) { /* ignore */ }
        Object.keys(userBigram).forEach(function (k) {
          merged[k] = Math.max(Number(merged[k] || 0), Number(userBigram[k] || 0));
        });
        userBigram = merged;
        localStorage.setItem(BIGRAM_KEY, JSON.stringify(userBigram));
      }
    } catch (e) { /* ignore */ }
  }
  function saveUserWords() {
    try {
      if (typeof localStorage !== 'undefined') {
        var byKey = {};
        try {
          var raw = localStorage.getItem(USER_WORDS_KEY);
          if (raw) {
            var disk = JSON.parse(raw);
            if (Array.isArray(disk)) {
              disk.forEach(function (w) {
                if (w && w.text && w.pinyin) byKey[w.text + '\x00' + w.pinyin] = { text: w.text, pinyin: w.pinyin, count: w.count || 1 };
              });
            }
          }
        } catch (e2) { /* ignore */ }
        userWords.forEach(function (w) {
          if (!w || !w.text || !w.pinyin) return;
          var key = w.text + '\x00' + w.pinyin;
          if (byKey[key]) byKey[key].count = Math.max(byKey[key].count || 1, w.count || 1);
          else byKey[key] = { text: w.text, pinyin: w.pinyin, count: w.count || 1 };
        });
        userWords = Object.keys(byKey).map(function (k) { return byKey[k]; })
          .sort(function (a, b) { return (b.count || 0) - (a.count || 0); }).slice(0, 300);
        localStorage.setItem(USER_WORDS_KEY, JSON.stringify(userWords));
      }
    } catch (e) { /* ignore */ }
  }
  loadStorage();
  if (typeof window !== 'undefined' && typeof window.addEventListener === 'function') {
    window.addEventListener('storage', function (ev) {
      if (!ev || !ev.key) return;
      if (ev.key === STORAGE_KEY || ev.key === BIGRAM_KEY || ev.key === USER_WORDS_KEY || ev.key === FUZZY_KEY) {
        if (ev.newValue == null) {
          if (ev.key === STORAGE_KEY) userFreq = {};
          if (ev.key === BIGRAM_KEY) userBigram = {};
          if (ev.key === USER_WORDS_KEY) userWords = [];
        } else {
          loadStorage();
        }
        invalidateCache();
      }
    });
  }

  function setFuzzy(flag) {
    fuzzyEnabled = !!flag;
    try {
      if (typeof localStorage !== 'undefined') localStorage.setItem(FUZZY_KEY, fuzzyEnabled ? '1' : '0');
    } catch (e) { /* ignore */ }
    invalidateCache();
  }
  function getFuzzy() { return fuzzyEnabled; }
  function getUserWords() { return userWords.slice(); }
  function clearUserData() {
    userFreq = {};
    userBigram = {};
    userWords = [];
    try {
      if (typeof localStorage !== 'undefined') {
        localStorage.removeItem(STORAGE_KEY);
        localStorage.removeItem(BIGRAM_KEY);
        localStorage.removeItem(USER_WORDS_KEY);
      }
    } catch (e) { /* ignore */ }
    invalidateCache();
  }

  function recordCommit(text, pinyinParts, prevText) {
    if (!text) return;
    var nextCnt = (userFreq[text] || 0) + 1;
    userFreq[text] = nextCnt;
    saveFreq();

    // 学习双词接续 Bigram
    if (prevText && prevText !== text && isHanString(prevText) && isHanString(text)) {
      if (!userBigram[prevText]) userBigram[prevText] = {};
      userBigram[prevText][text] = (userBigram[prevText][text] || 0) + 1;
      saveBigram();
    }

    // 自造词学习：>=2 汉字且带匹配音节
    if (pinyinParts && text.length >= 2 && text.length <= 8 && isHanString(text)) {
      var pyStr = Array.isArray(pinyinParts) ? pinyinParts.join("'") : String(pinyinParts).trim();
      var parts = normalizePinyinInput(pyStr.replace(/'/g, ' ')).split(/\s+/).filter(Boolean);
      if (parts.length === text.length) {
        var joined = parts.join("'");
        var found = false;
        for (var i = 0; i < userWords.length; i++) {
          if (userWords[i].text === text) {
            userWords[i].count = (userWords[i].count || 1) + 1;
            userWords[i].pinyin = joined;
            found = true;
            registerUserWord(text, joined, userWords[i].count);
            break;
          }
        }
        if (!found) {
          userWords.unshift({ text: text, pinyin: joined, count: 1 });
          if (userWords.length > 300) userWords.length = 300;
          registerUserWord(text, joined, 1);
        }
        saveUserWords();
      }
    }
    invalidateCache();
  }

  function boostScore(text, base) {
    var cnt = userFreq[text] || 0;
    return base + Math.min(cnt * 180, 1200);
  }

  // 模糊音展开（仅在 fuzzyEnabled === true 时启用，最多 8 条变体）
  var FUZZY_PAIRS = [
    ['zh', 'z'], ['ch', 'c'], ['sh', 's'],
    ['ang', 'an'], ['eng', 'en'], ['ing', 'in']
  ];
  function expandFuzzySyllable(syl) {
    var res = [syl];
    if (syl[0] === 'l') res.push('n' + syl.slice(1));
    else if (syl[0] === 'n') res.push('l' + syl.slice(1));
    for (var i = 0; i < FUZZY_PAIRS.length; i++) {
      var a = FUZZY_PAIRS[i][0], b = FUZZY_PAIRS[i][1];
      if (a.length === 2 && syl.indexOf(a) === 0) res.push(b + syl.slice(2));
      else if (a.length === 2 && syl.indexOf(b) === 0 && syl.indexOf(a) !== 0) res.push(a + syl.slice(1));
      else if (a.length === 3 && syl.slice(-3) === a) res.push(syl.slice(0, -3) + b);
      else if (a.length === 3 && syl.slice(-2) === b && syl.slice(-3) !== a) res.push(syl.slice(0, -2) + a);
    }
    var seen = {};
    return res.filter(function (s) {
      if (seen[s] || !SYLLABLE_SET[s]) return false;
      seen[s] = true;
      return true;
    }).slice(0, 4);
  }
  function expandFuzzyCompact(compact) {
    var out = [];
    var seen = {};
    seen[compact] = true;
    function pushV(v) {
      if (!seen[v] && out.length < 8) { seen[v] = true; out.push(v); }
    }
    // 针对已切分音节替换
    var segs = segmentPinyin(compact);
    if (segs.length && segs[0].parts.length) {
      var parts = segs[0].parts;
      for (var i = 0; i < parts.length; i++) {
        var alts = expandFuzzySyllable(parts[i]);
        for (var j = 0; j < alts.length; j++) {
          if (alts[j] === parts[i]) continue;
          var copy = parts.slice();
          copy[i] = alts[j];
          pushV(copy.join(''));
        }
      }
    }
    // 针对常见未切分串直接替换声母/韵母
    for (var k = 0; k < compact.length; k++) {
      var ch = compact[k];
      if (ch === 'z' || ch === 'c' || ch === 's') {
        if (compact[k + 1] === 'h') pushV(compact.slice(0, k + 1) + compact.slice(k + 2));
        else pushV(compact.slice(0, k + 1) + 'h' + compact.slice(k + 1));
      } else if (ch === 'n' && k + 1 < compact.length && compact[k + 1] !== 'g') {
        pushV(compact.slice(0, k + 1) + 'g' + compact.slice(k + 1));
      } else if (ch === 'n' && compact[k + 1] === 'g') {
        pushV(compact.slice(0, k + 1) + compact.slice(k + 2));
      }
    }
    return out;
  }

  // 26 键邻键误触与相邻倒序纠错
  function findTypoCorrections(compact) {
    if (!compact || compact.length < 3 || compact.length > 16) return [];
    var variants = [];
    var seen = {};
    seen[compact] = true;
    // 1) 相邻字母倒序（xioa -> xiao）
    for (var i = 0; i < compact.length - 1; i++) {
      if (compact[i] === compact[i + 1]) continue;
      var swapped = compact.slice(0, i) + compact[i + 1] + compact[i] + compact.slice(i + 2);
      if (!seen[swapped]) { seen[swapped] = true; variants.push(swapped); }
    }
    // 2) 单处 QWERTY 邻键替换（nihap -> nihao, womrn -> women）
    for (var p = 0; p < compact.length; p++) {
      var adj = QWERTY_ADJ[compact[p]] || '';
      for (var j = 0; j < adj.length; j++) {
        var sub = compact.slice(0, p) + adj[j] + compact.slice(p + 1);
        if (!seen[sub]) { seen[sub] = true; variants.push(sub); }
      }
    }
    var hits = [];
    var dpTried = 0;
    for (var v = 0; v < variants.length; v++) {
      var cand = variants[v];
      if (WORD_BY_COMPACT[cand]) {
        WORD_BY_COMPACT[cand].slice(0, 3).forEach(function (w) {
          hits.push({ text: w.text, pinyin: w.pinyin, score: w.score + 1650, type: 'typo-word' });
        });
      } else if (SYLLABLE_SET[cand]) {
        var chars = RAW_SYLLABLES[cand] || '';
        for (var c = 0; c < Math.min(chars.length, 4); c++) {
          hits.push({ text: chars[c], pinyin: cand, score: (CHAR_SCORE[cand][chars[c]] || 300) + 1250 - c * 40, type: 'typo-char' });
        }
      } else if (dpTried < 6 && cand.length >= 5) {
        // O(1) 校验开头是否像合法音节
        var hasHead = false;
        for (var l = Math.min(5, cand.length); l >= 2; l--) {
          if (SYLLABLE_SET[cand.slice(0, l)]) { hasHead = true; break; }
        }
        if (hasHead) {
          var dpR = dpCompose(cand, false, '');
          if (dpR.length && !dpR[0].partial) {
            dpTried++;
            hits.push({ text: dpR[0].text, pinyin: dpR[0].parts.join("'"), score: 1380 + dpR[0].text.length * 100, type: 'typo-dp' });
          }
        }
      }
    }
    hits.sort(function (a, b) { return b.score - a.score; });
    return hits.slice(0, 8);
  }

  // ===== 核心 DP 整句组句引擎（9 键 & 26 键共用）=====
  function dpCompose(seq, isT9, lockedSyl) {
    var n = seq.length;
    if (!n) return [];
    var BEAM = 8;
    var dp = new Array(n + 1);
    for (var i = 0; i <= n; i++) dp[i] = [];
    dp[0].push({ text: '', parts: [], score: 0, partial: false });

    function pushState(pos, cand) {
      var bucket = dp[pos];
      // 去重同名文本保留最高分
      for (var j = 0; j < bucket.length; j++) {
        if (bucket[j].text === cand.text) {
          if (cand.score > bucket[j].score) bucket[j] = cand;
          return;
        }
      }
      bucket.push(cand);
      bucket.sort(function (a, b) { return b.score - a.score; });
      if (bucket.length > BEAM) bucket.length = BEAM;
    }

    var wordMap = isT9 ? WORD_BY_DIGITS : WORD_BY_COMPACT;

    for (var pos = 0; pos < n; pos++) {
      var states = dp[pos];
      if (!states.length) continue;

      var maxLen = Math.min(18, n - pos);
      for (var len = maxLen; len >= 1; len--) {
        var sub = seq.slice(pos, pos + len);

        // 1) 词组匹配（多字词给予高额奖励；未输入分词符时对零声母拆分词降权）
        var words = wordMap[sub];
        if (words && words.length) {
          var wLimit = Math.min(words.length, 4);
          for (var wi = 0; wi < wLimit; wi++) {
            var w = words[wi];
            if (pos === 0 && lockedSyl && w.parts[0] !== lockedSyl) continue;
            var wordGain = w.score * 0.55 + w.len * 280 + len * 180 - 680;
            if (w.ambiguousZeroSplit) wordGain -= 900;
            // T9 防误拆：低频 2 字词若刚好吞掉一个高频单音节（如 7484=shui），适当降权
            if (isT9 && w.len === 2 && len >= 3 && len <= 5 && w.score < 880) {
              var wholeSyls = T9_SYLLABLE_INDEX[sub];
              if (wholeSyls && wholeSyls.length && sylPrio(wholeSyls[0]) >= 920) {
                wordGain -= 340;
              }
            }
            if (isT9 && w.score < 760) wordGain -= 220;
            for (var si = 0; si < states.length; si++) {
              var wPrevParts = states[si].parts;
              var wZeroPenalty = 0;
              if (wPrevParts.length > 0 && w.parts.length > 0 && /^[aoe]/.test(w.parts[0])) {
                if (SYLLABLE_SET[wPrevParts[wPrevParts.length - 1] + w.parts[0]]) wZeroPenalty = 720;
              }
              pushState(pos + len, {
                text: states[si].text + w.text,
                parts: wPrevParts.concat(w.parts),
                score: states[si].score + boostScore(w.text, wordGain) - wZeroPenalty - (si * 40),
                partial: states[si].partial
              });
            }
          }
        }

        // 2) 单音节精确匹配（len <= 6）：加切分惩罚 + 零声母拆分惩罚（如 xi+an vs xian）
        if (len <= 6) {
          var syls = isT9 ? (T9_SYLLABLE_INDEX[sub] || []) : (SYLLABLE_SET[sub] ? [sub] : []);
          if (syls.length) {
            var sLimit = Math.min(syls.length, 4);
            for (var xi = 0; xi < sLimit; xi++) {
              var syl = syls[xi];
              if (pos === 0 && lockedSyl && syl !== lockedSyl) continue;
              var chars = RAW_SYLLABLES[syl];
              if (!chars) continue;
              var ch = chars[0];
              var singleGain = Math.round(sylPrio(syl) * 0.25) + len * 175 - 260;
              if (xi > 0) singleGain -= xi * 135;
              for (var si2 = 0; si2 < states.length; si2++) {
                var prevParts = states[si2].parts;
                var zeroPenalty = 0;
                if (prevParts.length > 0 && /^[aoe]/.test(syl)) {
                  var merged = prevParts[prevParts.length - 1] + syl;
                  if (SYLLABLE_SET[merged]) zeroPenalty = 650;
                }
                pushState(pos + len, {
                  text: states[si2].text + ch,
                  parts: prevParts.concat([syl]),
                  score: states[si2].score + boostScore(ch, singleGain) - zeroPenalty - (si2 * 40),
                  partial: states[si2].partial
                });
              }
            }
          }
        }
      }

      // 3) 若末尾存在未输完的前缀单音节（保证输入一半也有稳态整句预览）
      if (pos > 0 && n - pos <= 5 && (dp[n].length === 0 || dp[n][0].partial)) {
        var rem = seq.slice(pos);
        var preSyl = null;
        if (isT9) {
          var pres = T9_PREFIX_INDEX[rem];
          if (pres && pres.length) preSyl = pres[0];
        } else {
          preSyl = ALL_SYLLABLES.find(function (s) { return s.indexOf(rem) === 0; });
        }
        if (preSyl && RAW_SYLLABLES[preSyl]) {
          for (var si3 = 0; si3 < Math.min(states.length, 2); si3++) {
            pushState(n, {
              text: states[si3].text + RAW_SYLLABLES[preSyl][0],
              parts: states[si3].parts.concat([rem]),
              score: states[si3].score + 60,
              partial: true
            });
          }
        }
      }
    }

    return dp[n];
  }

  // 对含手动分词符 ' 的输入按段独立 DP 并拼接
  function dpComposeWithSplit(raw, isT9, lockedSyl) {
    if (!raw) return [];
    if (raw.indexOf("'") === -1) {
      return dpCompose(raw, isT9, lockedSyl);
    }
    var chunks = raw.split("'").filter(Boolean);
    if (!chunks.length) return [];
    var acc = [{ text: '', parts: [], score: 0, partial: false }];
    for (var i = 0; i < chunks.length; i++) {
      var res = dpCompose(chunks[i], isT9, i === 0 ? lockedSyl : '');
      if (!res.length) return [];
      var nextAcc = [];
      for (var a = 0; a < Math.min(acc.length, 2); a++) {
        for (var b = 0; b < Math.min(res.length, 2); b++) {
          nextAcc.push({
            text: acc[a].text + res[b].text,
            parts: acc[a].parts.concat(res[b].parts),
            score: acc[a].score + res[b].score,
            partial: acc[a].partial || res[b].partial
          });
        }
      }
      nextAcc.sort(function (x, y) { return y.score - x.score; });
      acc = nextAcc.slice(0, 3);
    }
    return acc;
  }

  // 把数字串拆分成多条合法拼音路径（返回最多 maxPaths 条）
  function segmentDigits(digits, maxPaths, lockedPrefixSyl) {
    var clean = (digits || '').replace(/[^2-9']/g, '');
    if (!clean) return [];
    maxPaths = maxPaths || 12;

    if (clean.indexOf("'") !== -1) {
      var chunks = clean.split("'").filter(Boolean);
      var outParts = [];
      chunks.forEach(function (ch, idx) {
        var r = dpCompose(ch, true, idx === 0 ? lockedPrefixSyl : '');
        if (r.length && r[0].parts.length) outParts = outParts.concat(r[0].parts);
        else outParts.push(ch);
      });
      return [{ parts: outParts, complete: true, consumed: clean.replace(/'/g, '').length }];
    }

    var dpPaths = dpCompose(clean, true, lockedPrefixSyl);
    var results = dpPaths.map(function (p) {
      return { parts: p.parts, complete: !p.partial, consumed: clean.length };
    });

    // 补充其他常见首音节切分供手动 Y 切换
    var firstSyls = (lockedPrefixSyl ? [lockedPrefixSyl] : (getPrefixSyllables(clean).slice(0, 4).map(function (x) { return x.syllable; })));
    firstSyls.forEach(function (fs) {
      var ld = toDigits(fs);
      if (clean.indexOf(ld) === 0 && ld.length < clean.length) {
        var tail = dpCompose(clean.slice(ld.length), true, '');
        if (tail.length) {
          results.push({ parts: [fs].concat(tail[0].parts), complete: !tail[0].partial, consumed: clean.length });
        }
      }
    });

    var seen = {};
    var unique = [];
    for (var i = 0; i < results.length && unique.length < maxPaths; i++) {
      var k = results[i].parts.join("'");
      if (!seen[k] && results[i].parts.length > 0) {
        seen[k] = true;
        unique.push(results[i]);
      }
    }
    return unique;
  }

  // 把 26 键拼音串切分成多条合法音节路径
  function segmentPinyin(raw) {
    var s = normalizePinyinInput(raw).replace(/[^a-z']/g, '');
    if (!s) return [];
    var dpPaths = dpComposeWithSplit(s, false, '');
    var results = dpPaths.map(function (p) {
      return { parts: p.parts, complete: !p.partial, consumed: s.replace(/'/g, '').length };
    });
    if (!results.length) {
      results.push({ parts: [s.replace(/'/g, '')], complete: false, consumed: s.replace(/'/g, '').length });
    }
    var seen = {};
    var unique = [];
    for (var i = 0; i < results.length && unique.length < 8; i++) {
      var k = results[i].parts.join("'");
      if (!seen[k] && results[i].parts.length > 0) {
        seen[k] = true;
        unique.push(results[i]);
      }
    }
    return unique;
  }

  // 提取左侧音节列表（按频率降序！T9 灵魂）
  function getPrefixSyllables(digits) {
    digits = (digits || '').replace(/[^2-9]/g, '');
    if (!digits) return [];
    var found = [];
    var seen = {};

    var maxL = Math.min(6, digits.length);
    for (var l = maxL; l >= 1; l--) {
      var seg = digits.slice(0, l);
      var exact = T9_SYLLABLE_INDEX[seg];
      if (exact) {
        exact.forEach(function (syl) {
          if (!seen[syl]) {
            seen[syl] = true;
            found.push({ syllable: syl, digitsLen: l, exact: true, score: sylPrio(syl) + l * 45 });
          }
        });
      }
    }

    if (digits.length <= 4) {
      var pres = T9_PREFIX_INDEX[digits] || [];
      pres.forEach(function (syl) {
        if (!seen[syl]) {
          seen[syl] = true;
          found.push({ syllable: syl, digitsLen: digits.length, exact: false, score: sylPrio(syl) * 0.4 });
        }
      });
    }

    found.sort(function (a, b) {
      if (a.exact !== b.exact) return a.exact ? -1 : 1;
      return b.score - a.score;
    });
    return found.slice(0, 12);
  }

  // 主查询：九宫格 T9
  function queryT9(rawDigits, opts) {
    opts = opts || {};
    var raw = (rawDigits || '').replace(/[^2-9']/g, '').replace(/^'+/, '');
    var digits = raw.replace(/'/g, '');
    if (!digits) {
      return { input: '', displayPinyin: '', syllables: [], segments: [], candidates: [] };
    }

    var lockedSyl = opts.lockedSyllable || '';
    if (lockedSyl && digits.indexOf(toDigits(lockedSyl)) !== 0) {
      lockedSyl = '';
    }
    var segIdxReq = opts.segmentIndex || 0;
    var cacheKey = cacheVersion + '|t9|' + raw + '|' + lockedSyl + '|' + segIdxReq + '|' + (fuzzyEnabled ? 1 : 0);
    var cached = cacheGet(cacheKey);
    if (cached) return cached;

    var firstChunk = raw.split("'")[0] || digits;
    var syllables = getPrefixSyllables(firstChunk);
    var segments = segmentDigits(raw, 10, lockedSyl);
    var segIdx = Math.max(0, Math.min(opts.segmentIndex || 0, Math.max(0, segments.length - 1)));
    var activeSeg = segments[segIdx] || null;

    var candMap = {};
    function addCand(text, pinyin, consumedDigits, score, type) {
      if (!text) return;
      var s = boostScore(text, score);
      if (!candMap[text] || candMap[text].score < s) {
        candMap[text] = { text: text, pinyin: pinyin, consumed: consumedDigits, score: s, type: type };
      }
    }

    // 1. 完整数字词组精确命中（无手动分词符时，零声母拆分词降权，避免西安压过 xian）
    var hasManualSplit = raw.indexOf("'") !== -1;
    if (!hasManualSplit) {
      var exactWords = WORD_BY_DIGITS[digits] || [];
      exactWords.forEach(function (w) {
        if (!lockedSyl || w.parts[0] === lockedSyl) {
          var sc = w.ambiguousZeroSplit ? (w.score - 500) : (w.score + 1800);
          addCand(w.text, w.pinyin, digits.length, sc, w.ambiguousZeroSplit ? 'word-ambig' : 'word');
        }
      });
    } else {
      var splitChunks = raw.split("'").filter(Boolean);
      if (splitChunks.length >= 2) {
        (WORD_BY_DIGITS[digits] || []).forEach(function (w) {
          if (lockedSyl && w.parts[0] !== lockedSyl) return;
          // 核对分词边界是否刚好落在 w.parts 的音节边界上
          var boundaries = {};
          var acc = 0;
          for (var bi = 0; bi < w.parts.length - 1; bi++) {
            acc += toDigits(w.parts[bi]).length;
            boundaries[acc] = true;
          }
          var sAcc = 0;
          var matchAll = true;
          for (var si = 0; si < splitChunks.length - 1; si++) {
            sAcc += splitChunks[si].length;
            if (!boundaries[sAcc]) { matchAll = false; break; }
          }
          if (matchAll) {
            addCand(w.text, w.pinyin, digits.length, w.score + 2200, 'word');
          }
        });
      }
    }

    // 2. DP 整句自动组句（支持任意长度连打！）
    var dpResults = dpComposeWithSplit(raw, true, lockedSyl);
    dpResults.forEach(function (r, idx) {
      var base = (r.partial ? 920 : 1520) + r.text.length * 140 - idx * 90;
      addCand(r.text, r.parts.join("'"), digits.length, base, r.partial ? 'dp-partial' : 'dp');
    });

    // 3. 当前手动切分路径精确词组
    if (activeSeg) {
      var segKey = activeSeg.parts.join(' ');
      var sWords = WORD_BY_PINYIN[segKey];
      if (sWords) {
        sWords.forEach(function (w) {
          addCand(w.text, w.pinyin, digits.length, w.score + 1850, 'word');
        });
      }
    }

    // 4. T9 九键简拼（如 399 -> 打游戏, 64 -> 你好, 96 -> 我们）
    if (raw.indexOf("'") === -1 && digits.length >= 2 && digits.length <= 5) {
      var t9Init = WORD_BY_T9_INITIALS[digits] || [];
      t9Init.slice(0, 6).forEach(function (w) {
        if (!lockedSyl || w.parts[0][0] === lockedSyl[0]) {
          addCand(w.text, w.pinyin, digits.length, w.score + 380, 't9-initial');
        }
      });
    }

    // 5. 前缀词组命中（方便选前两字后继续拼）
    for (var len = Math.min(digits.length - 1, 14); len >= 2; len--) {
      var pre = digits.slice(0, len);
      var pWords = WORD_BY_DIGITS[pre];
      if (pWords) {
        pWords.slice(0, 4).forEach(function (w) {
          if (!lockedSyl || w.parts[0] === lockedSyl) {
            var psc = w.ambiguousZeroSplit ? (w.score - 400) : (w.score + len * 60 + 260);
            addCand(w.text, w.pinyin, len, psc, 'prefix-word');
          }
        });
      }
    }

    // 6. 首音节高频单字（选完自动扣除首音节数字，剩余数字继续出字）
    var firstSyls = [];
    if (lockedSyl) {
      firstSyls.push({ syllable: lockedSyl, digitsLen: Math.min(digits.length, toDigits(lockedSyl).length) });
    } else if (activeSeg && activeSeg.parts[0] && RAW_SYLLABLES[activeSeg.parts[0]]) {
      firstSyls.push({ syllable: activeSeg.parts[0], digitsLen: Math.min(digits.length, toDigits(activeSeg.parts[0]).length) });
      syllables.slice(0, 4).forEach(function (item) {
        if (item.syllable !== activeSeg.parts[0]) {
          firstSyls.push({ syllable: item.syllable, digitsLen: item.digitsLen });
        }
      });
    } else {
      syllables.slice(0, 5).forEach(function (item) {
        firstSyls.push({ syllable: item.syllable, digitsLen: item.digitsLen });
      });
    }

    firstSyls.forEach(function (fs, idx) {
      var chars = RAW_SYLLABLES[fs.syllable];
      if (!chars) return;
      var limit = idx === 0 ? 18 : 6;
      for (var i = 0; i < Math.min(chars.length, limit); i++) {
        var ch = chars[i];
        var base = (CHAR_SCORE[fs.syllable][ch] || 280) - idx * 65;
        addCand(ch, fs.syllable, fs.digitsLen, base, 'char');
      }
    });

    if (digits.length === 1 && DIGIT_LETTERS[digits]) {
      var ls = DIGIT_LETTERS[digits];
      for (var k = 0; k < ls.length; k++) {
        addCand(ls[k], ls[k], 1, 180 - k * 5, 'letter');
      }
    }

    // 7. 常见数字直出（如 666 / 233 / 520 置顶，其余 2–6 位作兜底数字候选）
    if (!hasManualSplit && digits.length >= 2 && digits.length <= 6) {
      var iconicScore = ICONIC_T9_NUMS[digits];
      addCand(digits, digits, digits.length, iconicScore || 360, 'number');
    }

    var candidates = Object.keys(candMap).map(function (k) { return candMap[k]; });
    candidates.sort(function (a, b) { return b.score - a.score; });

    var displayPinyin = activeSeg ? activeSeg.parts.join("'") : raw;

    var outT9 = {
      input: raw,
      displayPinyin: displayPinyin,
      syllables: syllables,
      segments: segments.map(function (s) { return s.parts.join("'"); }),
      activeSegmentIndex: segIdx,
      lockedSyllable: lockedSyl,
      candidates: candidates.slice(0, 48)
    };
    cacheSet(cacheKey, outT9);
    return outT9;
  }

  // 主查询：26 键全拼 / 简拼 / 整句
  function queryPinyin(rawInput, opts) {
    opts = opts || {};
    var clean = normalizePinyinInput(rawInput).replace(/[^a-z']/g, '').replace(/^'+/, '');
    var compact = clean.replace(/'/g, '');
    if (!compact) {
      return { input: '', displayPinyin: '', segments: [], candidates: [] };
    }
    var segIdxReqP = opts.segmentIndex || 0;
    var cacheKeyP = cacheVersion + '|py|' + clean + '|' + segIdxReqP + '|' + (fuzzyEnabled ? 1 : 0);
    var cachedP = cacheGet(cacheKeyP);
    if (cachedP) return cachedP;

    var segments = segmentPinyin(clean);
    var segIdx = Math.max(0, Math.min(segIdxReqP, Math.max(0, segments.length - 1)));
    var activeSeg = segments[segIdx] || null;

    var candMap = {};
    function addCand(text, pinyin, consumedLen, score, type) {
      if (!text) return;
      var s = boostScore(text, score);
      if (!candMap[text] || candMap[text].score < s) {
        candMap[text] = { text: text, pinyin: pinyin, consumed: consumedLen, score: s, type: type };
      }
    }

    // 1. 完整全拼词组精确命中（无手动分词符时，零声母拆分词降权，避免西安压过 xian）
    var hasManualSplitP = clean.indexOf("'") !== -1;
    if (!hasManualSplitP) {
      var exact = WORD_BY_COMPACT[compact] || [];
      exact.forEach(function (w) {
        var sc = w.ambiguousZeroSplit ? (w.score - 500) : (w.score + 1850);
        addCand(w.text, w.pinyin, compact.length, sc, w.ambiguousZeroSplit ? 'word-ambig' : 'word');
      });
    } else {
      var spKey = clean.split("'").filter(Boolean).join(' ');
      (WORD_BY_PINYIN[spKey] || []).forEach(function (w) {
        addCand(w.text, w.pinyin, compact.length, w.score + 2100, 'word');
      });
    }

    // 2. DP 整句自动组句（支持任意长度全拼）
    var dpResults = dpComposeWithSplit(clean, false, '');
    dpResults.forEach(function (r, idx) {
      var base = (r.partial ? 950 : 1580) + r.text.length * 140 - idx * 90;
      addCand(r.text, r.parts.join("'"), compact.length, base, r.partial ? 'dp-partial' : 'dp');
    });

    // 3. 当前切分词组
    if (activeSeg) {
      var sWords = WORD_BY_PINYIN[activeSeg.parts.join(' ')] || [];
      sWords.forEach(function (w) {
        addCand(w.text, w.pinyin, compact.length, w.score + 1900, 'word');
      });
    }

    // 4. 简拼（如 nh -> 你好, dyx -> 打游戏）
    if (clean.indexOf("'") === -1 && compact.length >= 2 && compact.length <= 5) {
      var initWords = WORD_BY_INITIALS[compact] || [];
      initWords.forEach(function (w) {
        addCand(w.text, w.pinyin, compact.length, w.score + 780, 'initial');
      });
    }

    // 5. 前缀词组
    for (var l = compact.length - 1; l >= 2; l--) {
      var pre = compact.slice(0, l);
      var pw = WORD_BY_COMPACT[pre];
      if (pw) {
        pw.slice(0, 4).forEach(function (w) {
          addCand(w.text, w.pinyin, l, w.score + l * 50 + 280, 'prefix-word');
        });
      }
    }

    // 6. 首音节单字
    var firstPart = activeSeg && activeSeg.parts[0] ? activeSeg.parts[0] : compact;
    if (RAW_SYLLABLES[firstPart]) {
      var chars = RAW_SYLLABLES[firstPart];
      var consumed = Math.min(compact.length, firstPart.length);
      for (var i = 0; i < Math.min(chars.length, 20); i++) {
        addCand(chars[i], firstPart, consumed, CHAR_SCORE[firstPart][chars[i]] || 300, 'char');
      }
    } else {
      var prefixMatches = ALL_SYLLABLES.filter(function (s) { return s.indexOf(firstPart) === 0; }).slice(0, 6);
      prefixMatches.forEach(function (syl, idx) {
        var chars = RAW_SYLLABLES[syl];
        for (var i = 0; i < Math.min(chars.length, idx === 0 ? 8 : 3); i++) {
          addCand(chars[i], syl, Math.min(compact.length, firstPart.length), (CHAR_SCORE[syl][chars[i]] || 280) - idx * 55, 'prefix-char');
        }
      });
    }

    // 6.5 中英混输高频词（如 fps/wifi/maxtool 置顶，ai 等有常用中文的排第 2–3 位）
    if (!hasManualSplitP && MIXED_EN_WORDS[compact]) {
      var enWord = MIXED_EN_WORDS[compact];
      var hasStrongZh = !!(WORD_BY_COMPACT[compact] && WORD_BY_COMPACT[compact].length) || !!SYLLABLE_SET[compact];
      addCand(enWord, compact, compact.length, hasStrongZh ? 1750 : 2400, 'mixed-en');
    }

    // 6.6 可选模糊音查询（z/zh, c/ch, s/sh, an/ang, en/eng, in/ing, l/n）
    if (fuzzyEnabled && !hasManualSplitP && compact.length >= 2) {
      var fVars = expandFuzzyCompact(compact);
      fVars.forEach(function (fv) {
        (WORD_BY_COMPACT[fv] || []).slice(0, 3).forEach(function (w) {
          addCand(w.text, w.pinyin, compact.length, w.score + 1620, 'fuzzy-word');
        });
        var fDp = dpCompose(fv, false, '');
        if (fDp.length && !fDp[0].partial) {
          addCand(fDp[0].text, fDp[0].parts.join("'"), compact.length, 1400 + fDp[0].text.length * 120, 'fuzzy-dp');
        }
      });
    }

    // 6.7 26 键邻键纠错 & 相邻字母倒序纠错（无精确词且无完整 DP，或 DP 被拆成含单字母音节的碎片如 xi+o+a）
    var hasCompleteDp = dpResults.some(function (r) {
      if (r.partial) return false;
      var hasTinyZero = r.parts.length >= 2 && r.parts.some(function (p) { return p.length === 1 && (p === 'a' || p === 'o' || p === 'e'); });
      return !hasTinyZero;
    });
    if (!hasManualSplitP && !MIXED_EN_WORDS[compact] && !(WORD_BY_COMPACT[compact] && WORD_BY_COMPACT[compact].length) && !hasCompleteDp && compact.length >= 3) {
      var typos = findTypoCorrections(compact);
      typos.forEach(function (th) {
        addCand(th.text, th.pinyin, compact.length, th.score, th.type);
      });
    }

    // 7. 原始英文兜底
    addCand(compact, compact, compact.length, 60, 'raw');

    var candidates = Object.keys(candMap).map(function (k) { return candMap[k]; });
    candidates.sort(function (a, b) { return b.score - a.score; });

    var outP = {
      input: clean,
      displayPinyin: activeSeg ? activeSeg.parts.join("'") : clean,
      segments: segments.map(function (s) { return s.parts.join("'"); }),
      activeSegmentIndex: segIdx,
      candidates: candidates.slice(0, 48)
    };
    cacheSet(cacheKeyP, outP);
    return outP;
  }

  // 联想词查询（融合：个人双词搭配 Bigram > 静态高频表 > 2.5 万词库动态后缀）
  function getPredictions(lastCommitted) {
    if (!lastCommitted) {
      return ['你好', '我们', '等一下', '打游戏', '谢谢大佬', '可以', '好的', '收到'];
    }
    var out = [];
    var seen = {};
    function pushP(w) {
      if (w && !seen[w] && out.length < 12) { seen[w] = true; out.push(w); }
    }
    // 1) 用户 Bigram 双词接续
    var bg = userBigram[lastCommitted];
    if (bg) {
      Object.keys(bg).sort(function (a, b) { return bg[b] - bg[a]; }).forEach(pushP);
    }
    // 2) 静态高频联想表
    var lastChar = lastCommitted.slice(-1);
    (PREDICTIONS[lastChar] || []).forEach(pushP);
    // 3) 动态词库前缀接续（双字优先，再单字）
    if (lastCommitted.length >= 2) {
      (DICT_PRED_INDEX[lastCommitted.slice(-2)] || []).forEach(pushP);
    }
    (DICT_PRED_INDEX[lastChar] || []).forEach(pushP);
    if (out.length) return out;
    return ['的', '了', '啊', '吗', '吧', '呢', '，', '。'];
  }

  // 从编码串扣除已消耗长度（兼容带 ' 的 26 键）
  function consumeInput(raw, consumedLen) {
    if (!raw || consumedLen <= 0) return raw || '';
    var seen = 0;
    for (var i = 0; i < raw.length; i++) {
      if (raw[i] === "'") continue;
      seen++;
      if (seen >= consumedLen) {
        var rest = raw.slice(i + 1).replace(/^'+/, '');
        return rest;
      }
    }
    return '';
  }

  return {
    DIGIT_LETTERS: DIGIT_LETTERS,
    toDigits: toDigits,
    queryT9: queryT9,
    queryPinyin: queryPinyin,
    getPrefixSyllables: getPrefixSyllables,
    segmentDigits: segmentDigits,
    segmentPinyin: segmentPinyin,
    getPredictions: getPredictions,
    consumeInput: consumeInput,
    recordCommit: recordCommit,
    setFuzzy: setFuzzy,
    getFuzzy: getFuzzy,
    getUserWords: getUserWords,
    clearUserData: clearUserData,
    stats: function () {
      return {
        syllables: ALL_SYLLABLES.length,
        words: RAW_WORDS.length
      };
    }
  };
});
