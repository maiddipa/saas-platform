import { EmailEditorComponent } from './email-editor.component';
import { translations } from './translations';
import { Component, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { ApiService, errorText } from './api';

interface Product { id:string; name:string; description:string; price:number; imageUrl?:string|null; isActive:boolean; weightGrams?:number|null; ingredients?:string|null; allergens?:string|null; }
interface Settings { shopName:string; shopEmail?:string|null; currency:string; shippingPrice:number|null; freeShippingFrom:number|null; minimumOrderAmount:number|null; deliveryDaysMin:number|null; deliveryDaysMax:number|null; cashOnDelivery:boolean; isActive:boolean; }
interface Item { productName:string; quantity:number; unitPrice:number; }
interface Order { id:string; customerName:string; customerPhone:string; customerEmail?:string; address:string; city?:string; postalCode?:string; note?:string; total:number; shippingPrice:number; status:string; createdAtUtc:string; estimatedDeliveryDate?:string; trackingNumber?:string; items:Item[]; }
const blankCheckout = () => ({customerName:'',customerPhone:'',customerEmail:'',address:'',city:'',postalCode:'',note:''});
const blankProduct = () => ({name:'',description:'',price:0,imageUrl:'',isActive:true,weightGrams:null as number|null,ingredients:'',allergens:''});
const blankSettings = () => ({shopName:'Butteria',shopEmail:'',shippingPrice:null as number|null,freeShippingFrom:null as number|null,minimumOrderAmount:0,deliveryDaysMin:2,deliveryDaysMax:5,isActive:false});

@Component({selector:'app-root',standalone:true,imports:[CommonModule,FormsModule,EmailEditorComponent],templateUrl:'./app.component.html'})
export class AppComponent implements OnInit {
  language:'bs'|'en'='bs';
  setLanguage(value:'bs'|'en'){this.language=value;localStorage.setItem('butteria-web-lang',value);document.documentElement.lang=value;document.documentElement.dir='ltr';}
  private initLanguage(){const v=localStorage.getItem('butteria-web-lang');this.setLanguage(v==='en'?'en':'bs');}
  tr(value:string):string {return this.language==='bs'?value:(translations[value]?.[this.language]??value);}

  private api=inject(ApiService);
  private readonly base='/api/public/butteria/shop';
  mode:'store'|'admin'='store'; tab:'products'|'orders'|'settings'|'reports'='products';
  reportFrom=new Date().toLocaleDateString('sv-SE',{timeZone:'Europe/Sarajevo'}).slice(0,7)+'-01';
  reportTo=new Date().toLocaleDateString('sv-SE',{timeZone:'Europe/Sarajevo'});
  reportLoadedFrom=''; reportLoadedTo=''; reportLoadedGroup='';
  printReport(){if(this.reportBusy||this.reportError||!this.reportRows.length)return;document.body.classList.add('printing-sales-report');try{window.print();}finally{document.body.classList.remove('printing-sales-report');}}
  reportGroup='month'; reportBusy=false; reportError='';
  reportRows:{period:string;orders:number;completed:number;cancelled:number;pending:number;revenue:number;shipping:number;pendingValue:number}[]=[];
  get reportTotal(){return this.reportRows.reduce((a,b)=>a+b.revenue,0);}
  get reportCompleted(){return this.reportRows.reduce((a,b)=>a+b.completed,0);}
  get reportShipping(){return this.reportRows.reduce((a,b)=>a+b.shipping,0);}
  get reportMax(){return Math.max(1,...this.reportRows.map(x=>x.revenue));}
  async loadReport(){if(this.reportBusy)return;this.reportRows=[];this.reportError='';if(!this.reportFrom||!this.reportTo||this.reportFrom>this.reportTo){this.reportError='Provjerite datume / Check dates';return;}this.reportBusy=true;try{const from=this.reportFrom,to=this.reportTo,group=this.reportGroup;const q=new URLSearchParams({from,to,group});this.reportRows=await firstValueFrom(this.api.get<typeof this.reportRows>('/api/admin/shop/sales-report?'+q.toString()));this.reportLoadedFrom=from;this.reportLoadedTo=to;this.reportLoadedGroup=group;}catch(e){this.reportError=errorText(e);}finally{this.reportBusy=false;}}
  authenticated=false; email=''; password=''; busy=false; loading=true; error='';
  adminError=''; adminNotice=''; adminBusy=false;
  products:Product[]=[]; adminProducts:Product[]=[]; orders:Order[]=[];
  settings:Settings|null=null; settingsDraft=blankSettings(); cart:Record<string,number>={}; search='';
  checkout=blankCheckout(); draft=blankProduct(); editId:string|null=null; imageFile:File|null=null;
  activeOrder:Order|null=null; statusDraft='New'; deliveryDraft=''; trackingDraft='';
  receipt:{id:string;total:number;estimatedDeliveryDate?:string;emailSent:boolean}|null=null;
  ngOnInit(){this.initLanguage();void this.refreshStore();if(location.hash==='#admin')void this.openAdmin();}
  get visibleProducts(){const q=this.search.trim().toLocaleLowerCase();return this.products.filter(p=>!q||(p.name+' '+p.description).toLocaleLowerCase().includes(q));}
  get cartProducts(){return this.products.filter(p=>this.quantity(p)>0);}
  get cartCount(){return this.cartProducts.reduce((n,p)=>n+this.quantity(p),0);}
  get subtotal(){return this.cartProducts.reduce((n,p)=>n+p.price*this.quantity(p),0);}
  get shipping(){const s=this.settings;if(!s||s.shippingPrice===null)return null;return s.freeShippingFrom!==null&&this.subtotal>=s.freeShippingFrom?0:s.shippingPrice;}
  get total(){return this.subtotal+(this.shipping??0);}
  get canCheckout(){return !!this.settings?.isActive&&this.settings.cashOnDelivery&&this.shipping!==null&&this.cartCount>0&&this.subtotal>=(this.settings.minimumOrderAmount??0);}
  quantity(p:Product){return this.cart[p.id]||0;}
  add(p:Product){this.cart[p.id]=Math.min(99,this.quantity(p)+1);this.receipt=null;}
  remove(p:Product){this.cart[p.id]=Math.max(0,this.quantity(p)-1);}
  async refreshStore(){this.loading=true;this.error='';try{
    this.products=await firstValueFrom(this.api.get<Product[]>(this.base+'/products'));
    try{this.settings=await firstValueFrom(this.api.get<Settings>(this.base+'/settings'));}catch(e){this.settings=null;if((e as {status?:number}).status!==404)this.error=errorText(e);}
  }catch(e){this.error=errorText(e);this.products=[];this.settings=null;}finally{this.loading=false;}}
  async placeOrder(){if(!this.canCheckout||this.busy)return;this.busy=true;this.error='';this.receipt=null;try{
    const items=this.cartProducts.map(p=>({productId:p.id,quantity:this.quantity(p)}));
    this.receipt=await firstValueFrom(this.api.post<{id:string;total:number;estimatedDeliveryDate?:string;emailSent:boolean}>(this.base+'/orders',{...this.checkout,items}));
    this.cart={};this.checkout=blankCheckout();
  }catch(e){this.error=errorText(e);}finally{this.busy=false;}}
  openStore(){this.mode='store';history.replaceState(null,'',location.pathname+location.search);void this.refreshStore();}
  async openAdmin(){this.mode='admin';location.hash='admin';this.adminError='';if(this.api.isLoggedIn()){try{await this.verifyTenant();this.authenticated=true;await this.loadAdmin();}catch(e){this.logout();this.adminError=errorText(e);}}}
  private async verifyTenant(){const r=await firstValueFrom(this.api.get<{slug:string}>('/api/admin/shop/identity'));if(r.slug!=='butteria')throw new Error(this.tr('Ovaj račun nije administrator Butteria prodavnice.'));}
  async login(){if(this.adminBusy)return;this.adminBusy=true;this.adminError='';try{
    const r=await firstValueFrom(this.api.login(this.email,this.password));
    if(r.role!=='CompanyAdmin')throw new Error(this.tr('Potreban je račun administratora Butteria prodavnice.'));
    this.api.setToken(r.token);await this.verifyTenant();this.authenticated=true;this.password='';await this.loadAdmin();
  }catch(e){this.api.clearToken();this.authenticated=false;this.adminError=e instanceof Error&&!(e as {status?:number}).status?e.message:errorText(e);}finally{this.adminBusy=false;}}
  logout(){this.api.clearToken();this.authenticated=false;this.adminProducts=[];this.orders=[];this.reportRows=[];this.activeOrder=null;this.settingsDraft=blankSettings();this.resetDraft();this.password='';}
  async loadAdmin(){this.adminError='';try{
    const [products,orders]=await Promise.all([firstValueFrom(this.api.get<Product[]>('/api/admin/shop/products')),firstValueFrom(this.api.get<Order[]>('/api/admin/shop/orders'))]);
    this.adminProducts=products;this.orders=orders;
    try{const s=await firstValueFrom(this.api.get<Settings>('/api/admin/shop/settings'));this.settingsDraft={shopName:s.shopName,shopEmail:s.shopEmail??'',shippingPrice:s.shippingPrice,freeShippingFrom:s.freeShippingFrom,minimumOrderAmount:s.minimumOrderAmount??0,deliveryDaysMin:s.deliveryDaysMin??2,deliveryDaysMax:s.deliveryDaysMax??5,isActive:s.isActive};}catch(e){if((e as {status?:number}).status!==404)throw e;}
  }catch(e){if([401,403].includes((e as {status?:number}).status??0))this.logout();this.adminError=errorText(e);}}
  edit(p:Product){this.editId=p.id;this.draft={name:p.name,description:p.description??'',price:p.price,imageUrl:p.imageUrl??'',isActive:p.isActive,weightGrams:p.weightGrams??null,ingredients:p.ingredients??'',allergens:p.allergens??''};this.imageFile=null;this.tab='products';}
  resetDraft(){this.editId=null;this.draft=blankProduct();this.imageFile=null;}
  selectImage(event:Event){const input=event.target as HTMLInputElement;const file=input.files?.[0];this.imageFile=null;if(file&&(!['image/jpeg','image/png','image/webp'].includes(file.type)||file.size>5_000_000)){this.adminError=this.tr('Odaberite JPG, PNG ili WebP do 5 MB.');input.value='';return;}this.imageFile=file??null;}
  async saveProduct(){if(this.adminBusy)return;this.adminBusy=true;this.adminError='';this.adminNotice='';try{
    const payload={...this.draft,imageUrl:this.draft.imageUrl.trim()||null};
    const p=await firstValueFrom(this.editId?this.api.put<Product>('/api/admin/shop/products/'+this.editId,payload):this.api.post<Product>('/api/admin/shop/products',payload));
    this.editId=p.id;
    if(this.imageFile){const form=new FormData();form.append('file',this.imageFile);await firstValueFrom(this.api.post<Product>('/api/admin/shop/products/'+p.id+'/image',form));}
    this.adminNotice=this.tr('Proizvod je sačuvan.');this.resetDraft();await this.loadAdmin();void this.refreshStore();
  }catch(e){this.adminError=errorText(e);if(this.editId)this.adminNotice=this.tr('Ako je proizvod već sačuvan, pokušajte ponovo učitati sliku.');}finally{this.adminBusy=false;}}
  async hide(p:Product){if(!confirm(this.tr('Sakriti proizvod ')+p.name+'?'))return;try{await firstValueFrom(this.api.delete('/api/admin/shop/products/'+p.id));await this.loadAdmin();void this.refreshStore();}catch(e){this.adminError=errorText(e);}}
  async saveSettings(){if(this.adminBusy||this.settingsDraft.shippingPrice===null)return;this.adminBusy=true;this.adminError='';this.adminNotice='';try{await firstValueFrom(this.api.put('/api/admin/shop/settings',this.settingsDraft));this.adminNotice=this.tr('Postavke su sačuvane.');void this.refreshStore();}catch(e){this.adminError=errorText(e);}finally{this.adminBusy=false;}}
  async viewOrder(o:Order){this.adminError='';try{this.activeOrder=await firstValueFrom(this.api.get<Order>('/api/admin/shop/orders/'+o.id));this.statusDraft=this.activeOrder.status;this.deliveryDraft=this.activeOrder.estimatedDeliveryDate??'';this.trackingDraft=this.activeOrder.trackingNumber??'';}catch(e){this.adminError=errorText(e);}}
  async saveStatus(){const o=this.activeOrder;if(!o||this.adminBusy)return;this.adminBusy=true;this.adminError='';this.adminNotice='';try{
    await firstValueFrom(this.api.patch('/api/admin/shop/orders/'+o.id+'/status',{status:this.statusDraft,estimatedDeliveryDate:this.deliveryDraft||null,trackingNumber:this.trackingDraft||null}));this.adminNotice=this.tr('Status sačuvan. Pri prvom slanju backend pokušava poslati email.');await this.loadAdmin();await this.viewOrder(o);
  }catch(e){this.adminError=errorText(e);}finally{this.adminBusy=false;}}
  async resend(){if(!this.activeOrder||this.adminBusy)return;this.adminBusy=true;this.adminError='';try{await firstValueFrom(this.api.post('/api/admin/shop/orders/'+this.activeOrder.id+'/resend-email',{}));this.adminNotice=this.tr('Email je prihvaćen za slanje.');}catch(e){this.adminError=errorText(e);}finally{this.adminBusy=false;}}
  print(){if(this.activeOrder)window.print();}
  statusLabel(s:string){return ({New:this.tr('Nova'),Shipped:this.tr('Poslana'),Completed:this.tr('Završena'),Cancelled:this.tr('Otkazana')} as Record<string,string>)[s]??s;}
}
