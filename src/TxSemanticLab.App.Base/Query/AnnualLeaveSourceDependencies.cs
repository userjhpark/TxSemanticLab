using System.Text.RegularExpressions;

namespace TxSemanticLab.App.Base.Query;

internal sealed record AnnualLeaveSourceBundle((int Start,string Text) Cap, (int Start,string Text) Basic, (int Start,string Text) Monthly);

internal static class AnnualLeaveSourceDependencies
{
    internal static bool IsLimitQuestion(string question)=>Regex.IsMatch(question,"연차")&&Regex.IsMatch(question,"최대|한도|상한");
    internal static bool IsCap(string text)=>Regex.IsMatch(Fold(text),@"제\d+항에따른휴가")&&Regex.IsMatch(text,"가산")&&Regex.IsMatch(text,"한도|상한");
    private static string Fold(string text)=>Regex.Replace(text,@"\s+","");
    internal static AnnualLeaveSourceBundle? Resolve(string text)
    {
        if(!Regex.IsMatch(text.Split('\n')[0],@"연차\s*유급\s*휴가"))return null;
        var blocks=SourcePassageSelector.Blocks(text);
        var caps=blocks.Where(b=>IsCap(b.Text)).ToArray();
        if(caps.Length!=1)return null;
        var refs=Regex.Matches(Fold(caps[0].Text),@"제(?<n>\d+)항에따른휴가").Select(m=>m.Groups["n"].Value).Distinct().ToArray();
        if(refs.Length!=1 || !int.TryParse(refs[0],out var number) || number<1 || number>20)return null;
        var basic=blocks.Where(b=>b.Text.TrimStart() is {Length:>0} value && char.GetNumericValue(value[0])==number).ToArray();
        if(basic.Length!=1)return null;
        var condition=Regex.Match(Fold(basic[0].Text),@"^[①-⑳]회사는(?<years>\d+)년간(?<rate>\d+)퍼센트이상출근한직원에게\d+일의유급휴가를주어야한다\.$");
        if(!condition.Success)return null;
        var alternate=@"^[①-⑳]회사는계속하여근로한기간이"+Regex.Escape(condition.Groups["years"].Value)+@"년미만인직원또는"+
            Regex.Escape(condition.Groups["years"].Value)+@"년간"+Regex.Escape(condition.Groups["rate"].Value)+@"퍼센트미만출근한직원에게\d+개월개근시\d+일의유급휴가를주어야한다\.$";
        var monthly=blocks.Where(b=>Regex.IsMatch(Fold(b.Text),alternate)).ToArray();
        if(monthly.Length!=1 || basic[0].Start==caps[0].Start || monthly[0].Start==caps[0].Start || monthly[0].Start==basic[0].Start)return null;
        return new(caps[0],basic[0],monthly[0]);
    }
}
