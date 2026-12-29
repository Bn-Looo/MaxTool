using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MaxTool.Audit
{
    // A conservative, non-executing reader for the first-party release page and its small
    // archived HTML fixtures. It never resolves URLs, evaluates scripts, or reads files.
    public static class ReleaseHtmlVerifier
    {
        sealed class Element
        {
            public string Name;
            public Element Parent;
            public Dictionary<string,string> Attr = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            public bool Hidden, Scope;
            public string Value(string key) { string v; return Attr.TryGetValue(key,out v)?v:""; }
            public bool Has(string key) { return Attr.ContainsKey(key); }
        }
        sealed class Region
        {
            public bool Hash, Name, GoodButton, BadButton;
            public bool Conflict;
        }
        static readonly HashSet<string> Void = new HashSet<string>("area base br col embed hr img input link meta param source track wbr".Split(' '));
        static readonly HashSet<string> NeverVisible = new HashSet<string>("head script style template noscript textarea title xmp iframe object select svg math".Split(' '));
        static readonly HashSet<string> Raw = new HashSet<string>("script style textarea title xmp iframe noscript".Split(' '));
        static readonly Regex HiddenStyle = new Regex(@"(?:^|;)\s*(?:display\s*:\s*none|visibility\s*:\s*(?:hidden|collapse)|content-visibility\s*:\s*hidden|opacity\s*:\s*0(?:\.0*)?)(?:\s*!important)?\s*(?:;|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static bool White(char c) { return c==' '||c=='\t'||c=='\r'||c=='\n'||c=='\f'; }
        static bool TagChar(char c) { return (c>='a'&&c<='z')||(c>='A'&&c<='Z')||(c>='0'&&c<='9')||c=='-'||c==':'; }
        static bool Token(string value,string needle) { return Array.IndexOf(value.Split(new char[]{' ','\t','\r','\n','\f'},StringSplitOptions.RemoveEmptyEntries),needle)>=0; }
        static int FindEnd(string s,int start)
        {
            char quote='\0';
            for(int p=start;p<s.Length;p++) {
                char c=s[p]; if(quote!='\0') { if(c==quote) quote='\0'; continue; }
                if(c=='\''||c=='"') quote=c; else if(c=='>')return p; else if(c=='<')return -1;
            } return -1;
        }
        static bool ParseAttrs(string s,int p,int end,Element e)
        {
            while(p<end) {
                while(p<end&&White(s[p]))p++;
                if(p==end || (s[p]=='/'&&p+1==end)) break;
                int start=p;
                while(p<end&&!White(s[p])&&s[p]!='='&&s[p]!='/'&&s[p]!='\''&&s[p]!='"'&&s[p]!='<')p++;
                if(start==p)return false;
                string name=s.Substring(start,p-start),value="";
                while(p<end&&White(s[p]))p++;
                if(p<end&&s[p]=='='){
                    p++;while(p<end&&White(s[p]))p++;
                    if(p==end)return false;
                    if(s[p]=='\''||s[p]=='"'){
                        char quote=s[p++];start=p;while(p<end&&s[p]!=quote)p++;
                        if(p==end)return false;value=s.Substring(start,p-start);p++;
                    }else{
                        start=p;while(p<end&&!White(s[p])){if(s[p]=='\''||s[p]=='"'||s[p]=='<'||s[p]=='='||s[p]=='`')return false;p++;}
                        value=s.Substring(start,p-start);
                    }
                }
                if(e.Attr.ContainsKey(name))return false;
                e.Attr.Add(name,WebUtility.HtmlDecode(value));
            }
            return true;
        }
        static bool IsBlock(Element e)
        {
            return e.Name=="section"||e.Name=="article"||e.Name=="main"||e.Has("data-release-block")||
                   e.Value("id")=="release"||Token(e.Value("class"),"release")||Token(e.Value("class"),"release-card");
        }
        static bool IsRelease(Element e)
        {
            return e.Value("id")=="release"||e.Has("data-release-block")||Token(e.Value("class"),"release")||Token(e.Value("class"),"release-card");
        }
        static Element OwningRegion(Element e)
        {
            // Only pair unmarked cards locally rather than borrowing a hash from
            // another DIV elsewhere on the page when no release landmark exists.
            Element fallback=null;
            for(Element p=e;p!=null;p=p.Parent){
                if(p.Scope && p.Parent!=null)return p;
                if(p.Name=="div" && fallback==null)fallback=p;
                if(p.Parent==null)return fallback??p;
            }
            return e;
        }
        static Region Get(Dictionary<Element,Region> all,Element e)
        {
            Region v;if(!all.TryGetValue(e,out v)){v=new Region();all.Add(e,v);}return v;
        }
        sealed class Signal {
            public Element Where;
            public bool Name, Hash, OtherHash, Button, WrongButton, Primary;
        }
        // Match ordinary static hiding selectors (tag, class, ID, descendants and child).
        // Ignore pseudo-elements (not the element itself). CSS that depends on dynamic state,
        // external resources or a viewport is not proof of a site's live visual behaviour.
        static readonly Regex CssPart=new Regex(@"^(?:[A-Za-z][\w-]*|\*)?(?:[.#][\w-]+)*$");
        static bool Simple(Element e,string sel) {
            if(e==null||String.IsNullOrEmpty(sel)||!CssPart.IsMatch(sel))return false;
            int pos=0;while(pos<sel.Length&&sel[pos]!='.'&&sel[pos]!='#')pos++;
            if(pos>0&&sel.Substring(0,pos)!="*"&&!String.Equals(sel.Substring(0,pos),e.Name,StringComparison.OrdinalIgnoreCase))return false;
            while(pos<sel.Length){char marker=sel[pos++];int from=pos;while(pos<sel.Length&&sel[pos]!='.'&&sel[pos]!='#')pos++;
                string n=sel.Substring(from,pos-from);if(marker=='#'?e.Value("id")!=n:!Token(e.Value("class"),n))return false;}
            return true;
        }
        static bool Selector(Element e,string[] parts,int at,ref int budget) {
            if(--budget<0)throw new FormatException("Visibility selector budget exceeded");
            if(at<0||!Simple(e,parts[at]))return false;
            if(at==0)return true;
            if(parts[at-1]==">")return at>=2 && Selector(e.Parent,parts,at-2,ref budget);
            for(var par=e.Parent;par!=null;par=par.Parent)if(Selector(par,parts,at-1,ref budget))return true;
            return false;
        }
        static bool Visible(Element e,List<string[]> hides,ref int budget) {
            if(e.Hidden)return false;
            for(var p=e;p!=null;p=p.Parent)
                foreach(var sel in hides) if(Selector(p,sel,sel.Length-1,ref budget))return false;
            return true;
        }
        static void ReadHideRules(string css,List<string[]> rules){
            css=Regex.Replace(css,@"/\*[\s\S]*?\*/","",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(500));
            foreach(Match m in Regex.Matches(css,@"(?<s>[^{}]+)\{(?<d>[^{}]*)\}",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(500))){
                if(!HiddenStyle.IsMatch(m.Groups["d"].Value))continue;
                foreach(var raw in m.Groups["s"].Value.Split(',')){
                    string t=raw.Trim();if(t.Length==0||t.Length>512)continue;
                    string[] parts=Regex.Split(t.Replace(">"," > ").Trim(),@"\s+");
                    if(parts.Length>8)continue;
                    bool supported=true;foreach(var part in parts)if(part!=">"&&!CssPart.IsMatch(part)){supported=false;break;}
                    if(supported){if(rules.Count>=1024)throw new FormatException("Too many hiding selectors");rules.Add(parts);}
                }
            }
        }
        static bool InstallLink(string href) { return Regex.IsMatch(href,@"\.exe(?:$|[?#])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant); }
        public static bool Verify(string html,int status,string package,string hash)
        {
            if(status!=200||String.IsNullOrEmpty(html)||html.Length>4*1024*1024||String.IsNullOrEmpty(package)||package.Length>255||
               !Regex.IsMatch(package,@"\A[A-Za-z0-9_.-]+\.exe\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)||
               hash==null||!Regex.IsMatch(hash,@"\A[0-9a-fA-F]{64}\z"))return false;
            Regex filename=new Regex(@"(?<![\w.\-])"+Regex.Escape(package)+@"(?![\w.\-])",RegexOptions.CultureInvariant);
            Regex digest=new Regex(@"(?<![0-9a-fA-F])[0-9a-fA-F]{64}(?![0-9a-fA-F])");
            Element root=new Element{Name="#fragment",Scope=true}, current=root; int depth=0,count=0;
            var signals=new List<Signal>();var hideRules=new List<string[]>();var regions=new Dictionary<Element,Region>();bool good=false,marked=false,hasExplicitRelease=false,hasBlock=false;
            for(int p=0;p<html.Length;){
                if(html[p]!='<'){
                    int q=html.IndexOf('<',p);if(q<0)q=html.Length;
                    if(!current.Hidden){
                        string text=WebUtility.HtmlDecode(html.Substring(p,q-p)); bool named=filename.IsMatch(text);var matches=digest.Matches(text);
                        if(named||matches.Count>0){
                            var signal=new Signal{Where=current,Name=named};
                            foreach(Match m in matches){if(String.Equals(m.Value,hash,StringComparison.OrdinalIgnoreCase))signal.Hash=true;else signal.OtherHash=true;}
                            signals.Add(signal);
                        }
                    }p=q;continue;
                }
                if(p+4<=html.Length&&String.CompareOrdinal(html,p,"<!--",0,4)==0){int z=html.IndexOf("-->",p+4,StringComparison.Ordinal);if(z<0)return false;p=z+3;continue;}
                if(p+1>=html.Length)return false;
                if(html[p+1]=='!'){int z=FindEnd(html,p+2);if(z<0)return false;p=z+1;continue;}
                bool closing=html[p+1]=='/';int j=p+(closing?2:1),k=j;
                if(k>=html.Length||!Char.IsLetter(html[k])){p++;continue;}
                while(k<html.Length&&TagChar(html[k]))k++;
                string tag=html.Substring(j,k-j).ToLowerInvariant();
                int end=FindEnd(html,k);if(end<0||++count>200000)return false;
                if(closing){
                    Element match=current;while(match!=root&&match.Name!=tag)match=match.Parent;
                    if(match!=root){while(current!=match){current=current.Parent;depth--;}current=current.Parent;depth--;}
                    p=end+1;continue;
                }
                Element e=new Element{Name=tag,Parent=current};if(!ParseAttrs(html,k,end,e))return false;
                // A base URL can silently redirect a seemingly local href to another origin.
                if(tag=="base"&&e.Has("href"))return false;
                e.Hidden=current.Hidden||NeverVisible.Contains(tag)||e.Has("hidden")||e.Has("inert")||
                     String.Equals(e.Value("aria-hidden"),"true",StringComparison.OrdinalIgnoreCase)||HiddenStyle.IsMatch(e.Value("style"));
                if(tag=="details"&&!e.Has("open"))e.Hidden=true;
                e.Scope=IsBlock(e);
                if(!e.Hidden&&e.Scope){hasBlock=true;hasExplicitRelease|=IsRelease(e);}
                if(!e.Hidden&&tag=="a"){
                    string href=e.Value("href");bool isBtn=Token(e.Value("class"),"btn");
                    bool primary=e.Has("data-main-download");bool expected=href==package||href=="./"+package;
                    bool disabled=e.Has("disabled")||String.Equals(e.Value("aria-disabled"),"true",StringComparison.OrdinalIgnoreCase);
                    if(primary||(isBtn&&InstallLink(href))){
                        bool ok=expected&&isBtn&&!disabled;
                        signals.Add(new Signal{Where=e,Button=ok,WrongButton=!ok,Primary=primary});
                    }
                }
                p=end+1;
                if(Raw.Contains(tag)){
                    int close=p;
                    for(;;){
                        close=html.IndexOf("</"+tag,close,StringComparison.OrdinalIgnoreCase);
                        if(close<0)return false;
                        int after=close+2+tag.Length;
                        while(after<html.Length&&White(html[after]))after++;
                        if(after<html.Length&&html[after]=='>'){
                            // STYLE in a template/foreign tree cannot style the published page.
                            if(tag=="style" && (current.Name=="head"||!current.Hidden))ReadHideRules(html.Substring(p,close-p),hideRules);
                            p=after+1;break;
                        }
                        close+=2+tag.Length;
                    }
                    continue;
                }
                bool foreignEmpty=(tag=="svg"||tag=="math"||current.Hidden)&&end>k&&html[end-1]=='/';
                if(!Void.Contains(tag)&&!foreignEmpty){current=e;if(++depth>256)return false;}
            }
            int budget=250000;
            foreach(var sig in signals){
                if(!Visible(sig.Where,hideRules,ref budget))continue;
                if(sig.Primary&&sig.WrongButton)return false;
                Region rr=Get(regions,OwningRegion(sig.Where));rr.Name|=sig.Name;rr.Hash|=sig.Hash;rr.Conflict|=sig.OtherHash;
                rr.GoodButton|=sig.Button;rr.BadButton|=sig.WrongButton;good|=sig.Button;marked|=sig.Primary&&sig.Button;
            }
            if(!good)return false;
            // Match BOTH identities inside a single explicit release block. On the real page
            // the hero hosts the unique primary button; release carries a printed filename+SHA.
            // Legacy flat fixtures may pair neighbouring anchor and SHA, never across sections.
            bool matched=false;
            foreach(var pair in regions){
                Element e=pair.Key; Region v=pair.Value;
                if(hasExplicitRelease && !IsRelease(e))continue;
                if(hasBlock && e==root)continue;
                if(v.Hash&&!v.Conflict&&!v.BadButton && (v.GoodButton || (marked&&IsRelease(e)&&v.Name)))matched=true;
            }
            return matched;
        }
    }
}
