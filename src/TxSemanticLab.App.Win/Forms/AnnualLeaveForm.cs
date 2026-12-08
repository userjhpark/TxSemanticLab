using System.Globalization;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Win.Forms;

public sealed class AnnualLeaveForm : Form
{
    private readonly DateTimePicker hire = DateField("입사일"), reference = DateField("기준일"), start = DateField("출근율 산정기간 시작일"), end = DateField("출근율 산정기간 종료일 미포함");
    private readonly NumericUpDown attendance = Number("출근율",100,2), used = Number("사용 연차",365,2), perfect = Number("완료 월 중 개근 월 수",12,0);
    private readonly CheckBox rateKnown = Check("출근율 입력값 확인"), usedKnown = Check("사용 연차 입력값 확인"), monthsKnown = Check("개근 월 수 입력값 확인 (1년 미만)");
    private readonly CheckBox standard = Check("통상·무기계약 근로자로 개별계약 우선/현재 휴직/별도 적용 조건이 없음을 확인"), continuous = Check("입사일부터 기준일까지 중단 없이 계속 재직 중임을 확인"), adjusted = Check("출근으로 보는 휴업·휴가·육아휴직 기간을 반영한 출근율/개근 기록임을 확인"), bucket = Check("사용 연차는 이번 산정분에 귀속된 일수임을 확인"), scope = Check("입사일 기준 산정기간별 검산임을 확인 (회사 총 잔여 연차·이월·수당 제외)");
    public AnnualLeaveInput Input => new(hire.Checked?hire.Value.Date:null,reference.Checked?reference.Value.Date:null,
        rateKnown.Checked?attendance.Value:null,usedKnown.Checked?used.Value:null,start.Checked?start.Value.Date:null,end.Checked?end.Value.Date:null,
        monthsKnown.Checked?(int)perfect.Value:null,continuous.Checked?true:null,adjusted.Checked?true:null,bucket.Checked?true:null,scope.Checked?true:null,standard.Checked?true:null);
    public string Question => $"연차 계산 · 입사일: {(Input.HireDate?.ToString("yyyy-MM-dd")??"미입력")} · {(Input.ReferenceDate.HasValue?"기준일: "+Input.ReferenceDate.Value.ToString("yyyy-MM-dd"):"기준일 미지정 (시스템 날짜)")} · 출근율: {(Input.AttendancePercent?.ToString(CultureInfo.InvariantCulture)??"미입력")}% · 사용: {(Input.UsedDays?.ToString(CultureInfo.InvariantCulture)??"미입력")}일";
    public AnnualLeaveForm()
    {
        Text="연차 계산 · 입력과 규정 확인"; Font=new Font("맑은 고딕",9); ClientSize=new Size(730,730); MinimumSize=new Size(650,600);
        StartPosition=FormStartPosition.CenterParent; MinimizeBox=false; MaximizeBox=false;
        var fields=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,AutoScroll=true,Padding=new Padding(15)};
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,230));fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        void Row(string label,Control control)
        { var row=fields.RowCount++;fields.RowStyles.Add(new RowStyle(SizeType.Absolute,35));fields.Controls.Add(new Label{Text=label,AutoSize=true,Padding=new Padding(0,6,0,0)},0,row);fields.Controls.Add(control,1,row); }
        Row("입사일 (체크하여 입력)",hire);Row("기준일 (미체크: 시스템 날짜)",reference);
        Row("출근율 (%)",attendance);Row("출근율 값 확인",rateKnown);
        Row("사용 연차 (일, 소수 허용)",used);Row("사용 일수 확인",usedKnown);
        Row("출근율 산정기간 시작 (포함)",start);Row("산정기간 종료 (포함하지 않음)",end);
        Row("1년 미만: 완료 월 중 개근 월 수",perfect);Row("월별 개근 기록 확인",monthsKnown);
        foreach(var control in new[]{continuous,adjusted,bucket,scope,standard})
        { var row=fields.RowCount++;fields.RowStyles.Add(new RowStyle(SizeType.Absolute,46));fields.Controls.Add(control,0,row);fields.SetColumnSpan(control,2); }
        var note=new Label {Dock=DockStyle.Top,Height=85,Padding=new Padding(15,8,15,0),Text="빈 값은 0으로 간주하지 않습니다. 출근율 산정기간은 최근 완료된 입사일 기준 1년입니다.\n1년 미만은 연 출근율로 개근 월 수를 추정하지 않습니다. 확인하지 못한 항목은 체크하지 마세요.\nPDF·승인 RDF의 조건이 부족하거나 충돌하면 계산을 보류하고 추가 확인을 요청합니다."};
        var buttons=new FlowLayoutPanel {Dock=DockStyle.Bottom,Height=48,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(8)};
        var submit=new Button{Text="규정 조회·계산",AutoSize=true,DialogResult=DialogResult.OK};var cancel=new Button{Text="취소",DialogResult=DialogResult.Cancel};buttons.Controls.Add(submit);buttons.Controls.Add(cancel);
        Controls.Add(fields);Controls.Add(note);Controls.Add(buttons);AcceptButton=submit;CancelButton=cancel;
    }
    private static DateTimePicker DateField(string name)=>new(){Format=DateTimePickerFormat.Custom,CustomFormat="yyyy-MM-dd",ShowCheckBox=true,Checked=false,AccessibleName=name,Width=200};
    private static NumericUpDown Number(string name,int maximum,int decimals)=>new(){Minimum=0,Maximum=maximum,DecimalPlaces=decimals,Width=140,AccessibleName=name};
    private static CheckBox Check(string text)=>new(){Text=text,AutoSize=true,MaximumSize=new Size(660,45),AccessibleName=text};
}
