import { EmailEditorComponent } from './email-editor.component';
import { Component, inject, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpClient } from '@angular/common/http';
import { ApiService, errorText } from './api';
import { config, cloudinary } from './config';

interface Product { id:string; name:string; description:string; price:number; imageUrl?:string; isActive:boolean; }
interface OrderItem { productName:string; quantity:number; unitPrice:number; }
interface Order { id:string; customerName:string; customerPhone:string; address:string; note?:string; total:number; status:string; createdAtUtc:string; items:OrderItem[]; }
@Component({selector:'app-root', standalone:true, imports:[CommonModule,FormsModule,EmailEditorComponent], templateUrl:'./app.component.html'})
export class AppComponent implements OnInit {
  private api = inject(ApiService); private http = inject(HttpClient);
  company = config.companyName;
  mode:'store'|'admin' = 'store'; adminLogged = this.api.isLoggedIn();
  email=''; password=''; busy=false; uploading=false; error=''; notice='';
  products:Product[]=[]; adminProducts:Product[]=[]; orders:Order[]=[]; cart:Record<string,number>={};
  checkout={customerName:'',customerPhone:'',address:'',note:''};
  editId:string|null=null;
  draft={name:'',description:'',price:0,imageUrl:'',isActive:true};
  publicBase=`/api/public/${config.companySlug}/shop`;
  ngOnInit():void {this.loadProducts();}
  get cartCount():number {return Object.values(this.cart).reduce((a,b)=>a+b,0);}
  get total():number {return this.products.reduce((sum,p)=>sum+p.price*(this.cart[p.id]||0),0);}
  quantity(p:Product):number{return this.cart[p.id]||0;}
  add(p:Product):void{this.cart[p.id]=Math.min(99,this.quantity(p)+1);}
  remove(p:Product):void{this.cart[p.id]=Math.max(0,this.quantity(p)-1);}
  clearMessages():void{this.error='';this.notice='';}
  loadProducts():void{this.api.get<Product[]>(`${this.publicBase}/products`).subscribe({next:r=>this.products=r,error:e=>this.error=errorText(e)});}
  openAdmin():void{this.clearMessages();this.mode='admin';if(this.adminLogged)this.loadAdmin();}
  openStore():void{this.clearMessages();this.mode='store';this.loadProducts();}
  login():void{
    this.clearMessages();this.busy=true;
    this.api.login(this.email,this.password).subscribe({next:r=>{
      this.busy=false;
      if(r.role!=='CompanyAdmin'){this.error='Ovaj račun nije administrator firme.';return;}
      this.api.setToken(r.token); this.adminLogged=true;this.password='';this.loadAdmin();
    },error:e=>{this.busy=false;this.error=errorText(e);}});
  }
  logout():void{this.api.clearToken();this.adminLogged=false;this.adminProducts=[];this.orders=[];this.clearMessages();}
  placeOrder():void{
    const items=this.products.filter(p=>this.quantity(p)>0).map(p=>({productId:p.id,quantity:this.quantity(p)}));
    if(!items.length){this.error='Korpa je prazna.';return;}
    this.clearMessages();this.busy=true;
    this.api.post<{id:string;total:number}>(`${this.publicBase}/orders`,{...this.checkout,items}).subscribe({next:r=>{
      this.busy=false;this.notice=`Narudžba #${r.id.slice(0,8)} je zaprimljena. Plaćanje pouzećem. Ukupno ${r.total.toFixed(2)} KM.`;
      this.cart={};this.checkout={customerName:'',customerPhone:'',address:'',note:''};
    },error:e=>{this.busy=false;this.error=errorText(e);}});
  }
  loadAdmin():void{
    this.api.get<Product[]>('/api/admin/shop/products').subscribe({next:r=>this.adminProducts=r,error:e=>this.error=errorText(e)});
    this.api.get<Order[]>('/api/admin/shop/orders').subscribe({next:r=>this.orders=r,error:e=>this.error=errorText(e)});
  }
  edit(p:Product):void{this.editId=p.id;this.draft={name:p.name,description:p.description,price:p.price,imageUrl:p.imageUrl||'',isActive:p.isActive};window.scrollTo({top:0,behavior:'smooth'});}
  resetDraft():void{this.editId=null;this.draft={name:'',description:'',price:0,imageUrl:'',isActive:true};}
  saveProduct():void{
    this.clearMessages();this.busy=true;
    const path='/api/admin/shop/products'+(this.editId?`/${this.editId}`:'');
    const request=this.editId?this.api.put<Product>(path,this.draft):this.api.post<Product>(path,this.draft);
    request.subscribe({next:()=>{this.busy=false;this.notice='Proizvod je sačuvan.';this.resetDraft();this.loadAdmin();this.loadProducts();},error:e=>{this.busy=false;this.error=errorText(e);}});
  }
  disableProduct(p:Product):void{
    if(!confirm(`Sakriti proizvod "${p.name}"?`))return;
    this.api.delete(`/api/admin/shop/products/${p.id}`).subscribe({next:()=>{this.notice='Proizvod je sakriven.';this.loadAdmin();this.loadProducts();},error:e=>this.error=errorText(e)});
  }
  setStatus(o:Order,status:string):void{
    this.api.patch(`/api/admin/shop/orders/${o.id}/status`,{status}).subscribe({next:()=>this.loadAdmin(),error:e=>this.error=errorText(e)});
  }
  uploadImage(event:Event):void{
    const file=(event.target as HTMLInputElement).files?.[0];if(!file)return;
    if(!cloudinary.cloudName||!cloudinary.unsignedUploadPreset){this.error='Unesite Cloudinary cloudName i unsignedUploadPreset u config.ts.';return;}
    if(!file.type.startsWith('image/')||file.size>5_000_000){this.error='Dozvoljene su slike do 5 MB.';return;}
    this.clearMessages();this.uploading=true;
    const form=new FormData();form.append('file',file);form.append('upload_preset',cloudinary.unsignedUploadPreset);
    this.http.post<{secure_url:string}>(`https://api.cloudinary.com/v1_1/${encodeURIComponent(cloudinary.cloudName)}/image/upload`,form)
      .subscribe({next:r=>{this.uploading=false;this.draft.imageUrl=r.secure_url;this.notice='Slika je postavljena.';},error:e=>{this.uploading=false;this.error=errorText(e);}});
  }
}
