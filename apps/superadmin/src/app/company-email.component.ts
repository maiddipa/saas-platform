import { Component, Input, OnChanges, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { ApiService,errorText } from './api';
interface Settings {senderEmail:string;senderName:string;replyToEmail:string;adminEmail:string;isEnabled:boolean;}
interface Log {id:string;templateType:string;accepted:boolean;result:string;createdAt:string;}
@Component({selector:'app-company-email',standalone:true,imports:[CommonModule,FormsModule],templateUrl:'./company-email.component.html'})
export class CompanyEmailComponent implements OnChanges{
 @Input() companyId=''; @Input() companyName='';
 private api=inject(ApiService); settings:Settings={senderEmail:'',senderName:'',replyToEmail:'',adminEmail:'',isEnabled:false};
 logs:Log[]=[];busy=false;error='';notice='';
 get path(){return '/api/superadmin/companies/'+this.companyId+'/email';}
 ngOnChanges(){void this.load();}
 async load(){const id=this.companyId;if(!id)return;this.busy=true;this.error='';this.notice='';this.logs=[];this.settings={senderEmail:'',senderName:this.companyName,replyToEmail:'',adminEmail:'',isEnabled:false};
 try{const [s,l]=await Promise.all([firstValueFrom(this.api.get<Settings>(this.path+'/settings')),firstValueFrom(this.api.get<Log[]>(this.path+'/logs'))]);if(id!==this.companyId)return;this.settings={senderEmail:s.senderEmail||'',senderName:s.senderName||this.companyName,replyToEmail:s.replyToEmail||'',adminEmail:s.adminEmail||'',isEnabled:s.isEnabled};this.logs=l;}catch(e){if(id===this.companyId)this.error=errorText(e);}finally{if(id===this.companyId)this.busy=false;}}
 async save(){if(this.busy||!this.companyId)return;const id=this.companyId;this.busy=true;this.error='';this.notice='';try{await firstValueFrom(this.api.put(this.path+'/settings',this.settings));if(id===this.companyId)this.notice='Email postavke su sačuvane.';}catch(e){if(id===this.companyId)this.error=errorText(e);}finally{if(id===this.companyId)this.busy=false;}}
}