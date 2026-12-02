import { Component, Input, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { ApiService, errorText } from './api';

interface EmailTemplate {templateType:string;subject:string;bodyText:string;logoUrl:string|null;primaryColor:string;}
interface EmailSettings {senderName:string;senderEmail:string;replyToEmail?:string;isEnabled:boolean;}
interface TemplateResponse {tokens:string[];templates:EmailTemplate[];sample:Record<string,string>;details:Record<string,string>;}
@Component({
  selector:'app-email-editor',standalone:true,imports:[CommonModule,FormsModule],
  templateUrl:'./email-editor.component.html',
  styles:[':host{display:block;margin:18px 0}.editor{display:grid;gap:14px}.editor label{display:grid;gap:6px}.editor input,.editor textarea,.editor select{width:100%;padding:10px;border:1px solid #ccc;border-radius:8px}.editor textarea{min-height:180px}.editor input[type=color]{height:42px;width:75px;padding:4px}.controls{display:flex;flex-wrap:wrap;gap:8px}.controls button{padding:9px 14px;border:1px solid #bbb;border-radius:9px;background:#fff;color:#254437;cursor:pointer}.controls button:disabled{opacity:.5;cursor:not-allowed}.preview{padding:18px;background:#fafafa;border:1px solid #ddd;border-top:8px solid #304c37;border-radius:10px;color:#292929}.preview img{max-width:160px;max-height:100px;object-fit:contain}.preview pre{white-space:pre-wrap;overflow-wrap:anywhere;font:inherit}.error{color:#a02424}.ok{color:#167044}']
})
export class EmailEditorComponent implements OnInit {
  @Input() language:'bs'|'en'|'ar'='bs';
  private api=inject(ApiService);
  data:TemplateResponse|null=null;settings:EmailSettings|null=null;
  selected='';draft:EmailTemplate|null=null;busy=false;message='';error='';
  ngOnInit(){void this.load();}
  l(bs:string,en:string,ar:string){return this.language==='ar'?ar:this.language==='en'?en:bs;}
  async load(){this.busy=true;this.error='';try{
    const [data,settings]=await Promise.all([firstValueFrom(this.api.get<TemplateResponse>('/api/admin/email/templates')),firstValueFrom(this.api.get<EmailSettings>('/api/admin/email/settings'))]);
    this.data=data;this.settings=settings;this.choose(this.selected||data.templates[0]?.templateType||'');
  }catch(e){this.error=errorText(e);}finally{this.busy=false;}}
  choose(type:string){this.selected=type;const t=this.data?.templates.find(x=>x.templateType===type);this.draft=t?{...t}:null;this.message='';}
  token(key:string){return '{{'+key+'}}';}
  append(key:string){if(this.draft)this.draft.bodyText+=' '+this.token(key);}
  expand(value:string){return value.replace(/\{\{([^{}]+)\}\}/g,(_,key:string)=>this.data?.sample[key]??'');}
  previewBody(){return this.draft?this.expand(this.draft.bodyText)+(this.data?.details[this.selected]??''):'';}
  title(type:string){const names:Record<string,[string,string,string]>={
    OrderConfirmed:['Potvrda narudžbe','Order confirmation','تأكيد الطلب'],OrderShipped:['Paket poslan','Order shipped','تم شحن الطلب'],OrderCompleted:['Narudžba završena','Order completed','اكتمل الطلب'],OrderCancelled:['Narudžba otkazana','Order cancelled','تم إلغاء الطلب'],OrderAdmin:['Nova narudžba – admin','New order – admin','طلب جديد – الإدارة'],BookingReceived:['Zahtjev zaprimljen','Booking received','تم استلام طلب الموعد'],BookingConfirmed:['Termin potvrđen','Booking confirmed','تم تأكيد الموعد'],BookingCancelled:['Termin otkazan','Booking cancelled','تم إلغاء الموعد'],BookingAdmin:['Novi termin – admin','New booking – admin','موعد جديد – الإدارة']};
    const v=names[type];return v?this.l(...v):type;}
  async save(){if(!this.draft||this.busy)return;this.busy=true;this.error='';this.message='';try{
    const t=await firstValueFrom(this.api.put<EmailTemplate>('/api/admin/email/templates/'+encodeURIComponent(this.selected),{...this.draft,logoUrl:this.draft.logoUrl?.trim()||null}));
    if(this.data)this.data.templates=this.data.templates.map(x=>x.templateType===t.templateType?t:x);this.draft={...t};
    this.message=this.l('Predložak je sačuvan.','Template saved.','تم حفظ القالب.');
  }catch(e){this.error=errorText(e);}finally{this.busy=false;}}
  async test(){if(!this.draft||this.busy)return;this.busy=true;this.error='';this.message='';try{
    await firstValueFrom(this.api.post('/api/admin/email/test',{templateType:this.selected}));
    this.message=this.l('Testni email je prihvaćen za slanje na email vašeg naloga.','Test email accepted for sending to your account email.','تم قبول رسالة الاختبار لإرسالها إلى بريد حسابك.');
  }catch(e){this.error=errorText(e);}finally{this.busy=false;}}
}
