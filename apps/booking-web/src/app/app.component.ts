import { EmailEditorComponent } from './email-editor.component';
import { translations } from './translations';
import { Component, inject, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ApiService, errorText } from './api';
import { config } from './config';

interface Service { id:string; name:string; durationMinutes:number; price:number; isActive:boolean; }
interface Employee { id:string; name:string; isActive:boolean; }
interface Hour { id:string; employeeId:string; dayOfWeek:string; start:string; end:string; }
interface TimeOff { id:string; employeeId:string; startUtc:string; endUtc:string; }
interface Appointment { id:string; employeeId:string; serviceId:string; customerName:string; customerPhone:string; customerEmail?:string; startUtc:string; endUtc:string; status:string; }
@Component({selector:'app-root',standalone:true,imports:[CommonModule,FormsModule,EmailEditorComponent],templateUrl:'./app.component.html'})
export class AppComponent implements OnInit {
  language:'bs'|'en'|'ar'='bs';
  setLanguage(value:'bs'|'en'|'ar'){this.language=value;localStorage.setItem('booking-web-lang',value);document.documentElement.lang=value;document.documentElement.dir=value==='ar'?'rtl':'ltr';}
  private initLanguage(){const v=localStorage.getItem('booking-web-lang');this.setLanguage(v==='en'||v==='ar'?v:'bs');}
  tr(value:string):string {return this.language==='bs'?value:(translations[value]?.[this.language]??value);}

  private api = inject(ApiService);
  company=config.companyName;
  publicBase=`/api/public/${config.companySlug}/booking`;
  mode:'booking'|'admin'='booking'; adminLogged=this.api.isLoggedIn();
  email='';password='';busy=false;error='';notice='';
  services:Service[]=[]; employees:Employee[]=[];
  adminServices:Service[]=[];adminEmployees:Employee[]=[];hours:Hour[]=[];timeOff:TimeOff[]=[];appointments:Appointment[]=[];
  serviceId='';employeeId='';date=this.tomorrowLocal();
  slots:string[]=[];selectedSlot='';
  customer={customerName:'',customerPhone:'',customerEmail:''};
  draftService={name:'',durationMinutes:30,price:0,isActive:true};serviceEditId:string|null=null;
  draftEmployee={name:'',isActive:true};employeeEditId:string|null=null;
  newHour={employeeId:'',dayOfWeek:'Monday',start:'09:00',end:'17:00'};
  newOff={employeeId:'',start:'',end:''};
  days=[{value:'Monday',label:this.tr('Ponedjeljak')},{value:'Tuesday',label:this.tr('Utorak')},{value:'Wednesday',label:this.tr('Srijeda')},{value:'Thursday',label:this.tr('Četvrtak')},{value:'Friday',label:this.tr('Petak')},{value:'Saturday',label:this.tr('Subota')},{value:'Sunday',label:this.tr('Nedjelja')}];
  private tomorrowLocal():string {const d=new Date();d.setDate(d.getDate()+1);return `${d.getFullYear()}-${String(d.getMonth()+1).padStart(2,'0')}-${String(d.getDate()).padStart(2,'0')}`;}
  ngOnInit():void{this.initLanguage();this.loadPublic();}
  clearMessages():void{this.error='';this.notice='';}
  loadPublic():void{
    this.api.get<Service[]>(this.publicBase+'/services').subscribe({next:r=>{this.services=r;if(!r.some(s=>s.id===this.serviceId))this.serviceId=r[0]?.id||'';},error:e=>this.error=errorText(e)});
    this.api.get<Employee[]>(this.publicBase+'/employees').subscribe({next:r=>{this.employees=r;if(!r.some(e=>e.id===this.employeeId))this.employeeId=r[0]?.id||'';},error:e=>this.error=errorText(e)});
  }
  serviceName(id:string):string{return this.adminServices.find(x=>x.id===id)?.name||this.tr('Usluga');}
  employeeName(id:string):string{return this.adminEmployees.find(x=>x.id===id)?.name||this.tr('Radnik');}
  dayName(day:string):string{return this.days.find(x=>x.value===day)?.label||day;}
  servicePrice():number{return this.services.find(s=>s.id===this.serviceId)?.price||0;}
  onSelectionChange():void{this.slots=[];this.selectedSlot='';}
  loadSlots(clear = true):void{
    if (clear) this.clearMessages();if(!this.serviceId||!this.employeeId||!this.date){this.error=this.tr('Odaberite uslugu, radnika i datum.');return;}
    this.busy=true;this.selectedSlot='';
    const query=`?serviceId=${encodeURIComponent(this.serviceId)}&employeeId=${encodeURIComponent(this.employeeId)}&date=${this.date}`;
    this.api.get<string[]>(this.publicBase+'/availability'+query).subscribe({next:r=>{this.slots=r;this.busy=false;},error:e=>{this.busy=false;this.error=errorText(e);}});
  }
  book():void{
    if(!this.selectedSlot){this.error=this.tr('Prvo odaberite slobodan termin.');return;}
    this.clearMessages();this.busy=true;
    this.api.post<{id:string;status:string}>(this.publicBase+'/appointments',{
      serviceId:this.serviceId,employeeId:this.employeeId,startUtc:this.selectedSlot,...this.customer
    }).subscribe({next:r=>{
      this.busy=false;this.notice=this.language==='bs'?`Zahtjev #${r.id.slice(0,8)} je zaprimljen i čeka potvrdu administratora.`:this.language==='ar'?`تم استلام الطلب #${r.id.slice(0,8)} وهو بانتظار الموافقة.`:`Request #${r.id.slice(0,8)} received and awaiting approval.`;
      this.customer={customerName:'',customerPhone:'',customerEmail:''};this.selectedSlot='';this.loadSlots(false);
    },error:e=>{this.busy=false;this.error=errorText(e);this.loadSlots(false);}});
  }
  openAdmin():void{this.clearMessages();this.mode='admin';if(this.adminLogged)this.loadAdmin();}
  openBooking():void{this.clearMessages();this.mode='booking';this.loadPublic();}
  login():void{
    this.clearMessages();this.busy=true;this.api.login(this.email,this.password).subscribe({next:r=>{
      this.busy=false;if(r.role!=='CompanyAdmin'){this.error=this.tr('Ovaj račun nije administrator firme.');return;}
      this.api.setToken(r.token);this.adminLogged=true;this.password='';this.loadAdmin();
    },error:e=>{this.busy=false;this.error=errorText(e);}});
  }
  logout():void{this.api.clearToken();this.adminLogged=false;this.clearMessages();}
  loadAdmin():void{
    this.api.get<Service[]>('/api/admin/booking/services').subscribe({next:r=>this.adminServices=r,error:e=>this.error=errorText(e)});
    this.api.get<Employee[]>('/api/admin/booking/employees').subscribe({next:r=>{this.adminEmployees=r;if(!this.newHour.employeeId)this.newHour.employeeId=r[0]?.id||'';if(!this.newOff.employeeId)this.newOff.employeeId=r[0]?.id||'';},error:e=>this.error=errorText(e)});
    this.api.get<Hour[]>('/api/admin/booking/working-hours').subscribe({next:r=>this.hours=r,error:e=>this.error=errorText(e)});
    this.api.get<TimeOff[]>('/api/admin/booking/time-off').subscribe({next:r=>this.timeOff=r,error:e=>this.error=errorText(e)});
    this.api.get<Appointment[]>('/api/admin/booking/appointments').subscribe({next:r=>this.appointments=r,error:e=>this.error=errorText(e)});
  }
  editService(s:Service):void{this.serviceEditId=s.id;this.draftService={name:s.name,durationMinutes:s.durationMinutes,price:s.price,isActive:s.isActive};}
  resetService():void{this.serviceEditId=null;this.draftService={name:'',durationMinutes:30,price:0,isActive:true};}
  saveService():void{
    this.clearMessages();this.busy=true;const id=this.serviceEditId;
    const path='/api/admin/booking/services'+(id?`/${id}`:'');
    const req=id?this.api.put(path,this.draftService):this.api.post(path,this.draftService);
    req.subscribe({next:()=>{this.busy=false;this.notice=this.tr('Usluga je sačuvana.');this.resetService();this.loadAdmin();this.loadPublic();},error:e=>{this.busy=false;this.error=errorText(e);}});
  }
  editEmployee(e:Employee):void{this.employeeEditId=e.id;this.draftEmployee={name:e.name,isActive:e.isActive};}
  resetEmployee():void{this.employeeEditId=null;this.draftEmployee={name:'',isActive:true};}
  saveEmployee():void{
    this.clearMessages();this.busy=true;const id=this.employeeEditId;
    const path='/api/admin/booking/employees'+(id?`/${id}`:'');
    const req=id?this.api.put(path,this.draftEmployee):this.api.post(path,this.draftEmployee);
    req.subscribe({next:()=>{this.busy=false;this.notice=this.tr('Radnik je sačuvan.');this.resetEmployee();this.loadAdmin();this.loadPublic();},error:e=>{this.busy=false;this.error=errorText(e);}});
  }
  saveHour():void{
    this.clearMessages();this.busy=true;
    this.api.post('/api/admin/booking/working-hours',{
      employeeId:this.newHour.employeeId,dayOfWeek:this.newHour.dayOfWeek,
      start:this.newHour.start+':00',end:this.newHour.end+':00'
    }).subscribe({next:()=>{this.busy=false;this.notice=this.tr('Radno vrijeme je dodano.');this.loadAdmin();},error:e=>{this.busy=false;this.error=errorText(e);}});
  }
  deleteHour(h:Hour):void{
    this.api.delete(`/api/admin/booking/working-hours/${h.id}`).subscribe({next:()=>this.loadAdmin(),error:e=>this.error=errorText(e)});
  }
  saveTimeOff():void{
    if(!this.newOff.start||!this.newOff.end){this.error=this.tr('Odaberite početak i kraj odsustva.');return;}
    this.clearMessages();this.busy=true;
    this.api.post('/api/admin/booking/time-off',{
      employeeId:this.newOff.employeeId,startUtc:new Date(this.newOff.start).toISOString(),endUtc:new Date(this.newOff.end).toISOString()
    }).subscribe({next:()=>{this.busy=false;this.notice=this.tr('Odsustvo je dodano.');this.newOff.start='';this.newOff.end='';this.loadAdmin();},error:e=>{this.busy=false;this.error=errorText(e);}});
  }
  deleteTimeOff(off:TimeOff):void{
    this.api.delete(`/api/admin/booking/time-off/${off.id}`).subscribe({next:()=>this.loadAdmin(),error:e=>this.error=errorText(e)});
  }
  approveAppointment(a:Appointment):void{
    if(!confirm(this.tr('Potvrditi ovaj termin?')))return;
    this.clearMessages();this.busy=true;
    this.api.patch<{emailSent:boolean}>(`/api/admin/booking/appointments/${a.id}/status`,{status:'Confirmed'})
      .subscribe({next:r=>{this.busy=false;this.notice=this.tr('Termin je potvrđen.') +
        (a.customerEmail ? (r.emailSent ? this.tr(' Email potvrda je poslana.') : this.tr(' Email nije poslan; provjerite SMTP konfiguraciju.')) : this.tr(' Klijent nije unio email adresu.'));
        this.loadAdmin();},error:e=>{this.busy=false;this.error=errorText(e);}});
  }
  cancelAppointment(a:Appointment):void{
    if(!confirm(a.status==='Pending'?this.tr('Odbiti zahtjev za termin?'):this.tr('Otkazati potvrđeni termin?')))return;
    this.api.patch(`/api/admin/booking/appointments/${a.id}/status`,{status:'Cancelled'}).subscribe({next:()=>{this.notice=this.tr('Zahtjev je odbijen ili termin otkazan.');this.loadAdmin();},error:e=>this.error=errorText(e)});
  }
}
