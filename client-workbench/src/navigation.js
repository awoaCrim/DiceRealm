// The DM workbench has two layers: the admin pages (rooms, player accounts, AI settings) in the sidebar,
// and one opened room, which is the game table at #/room with every room page as a window over it.
export const adminPages=[
  {id:'campaigns',icon:'home',label:'房间'},
  {id:'users',icon:'user',label:'玩家账号'},
  {id:'ai',icon:'gear',label:'AI 设置'}
];

// The request log is read while tuning the model, so it shares the AI settings entry.
const adminGroups=[[{id:'ai',label:'AI 设置'},{id:'requests',label:'请求日志'}]];
export const adminSection=path=>adminGroups.find(group=>group.some(page=>page.id===path))?.[0].id||path;

// The pages that share one sidebar entry, in heading order.
export const siblingPages=path=>adminGroups.find(group=>group.some(page=>page.id===path))||[];
